using System.Text.Json;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;
using Npgsql;

namespace FleetControl.Tests.Integration;

/// <summary>PostgresEventStore: beklenen sürüm, yinelemeye dayanıklı olgu, aynı işlemde projeksiyon.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class EventStoreTests(PostgresFixture pg) : IAsyncLifetime
{
    private sealed record Noted(string Text) : DomainEvent;

    private static readonly EventTypeRegistry Registry = new EventTypeRegistry().Register<Noted>();
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly string _schema = $"es_{Guid.NewGuid():N}"[..20];
    private NpgsqlDataSource _ds = null!;

    public async Task InitializeAsync()
    {
        _ds = NpgsqlDataSource.Create(pg.ConnectionString);
        // missions.events ile aynı şablon (plan 6.3)
        await using var cmd = _ds.CreateCommand($"""
            CREATE SCHEMA {_schema};
            CREATE TABLE {_schema}.events (
              global_seq bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, event_id uuid NOT NULL UNIQUE,
              stream_id uuid NOT NULL, version int NOT NULL, event_type text NOT NULL, payload jsonb NOT NULL,
              metadata jsonb NOT NULL, occurred_at timestamptz NOT NULL, recorded_at timestamptz NOT NULL DEFAULT now(),
              UNIQUE (stream_id, version));
            CREATE TABLE {_schema}.projection (stream_id uuid PRIMARY KEY, events int NOT NULL);
            """);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync() => await _ds.DisposeAsync();

    private static NewEvent New(string text, string source = EventSources.Server, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), new Noted(text) { OccurredAt = T0 }, new EventMetadata(source, "veh-01", "op", "c-1"));

    /// <summary>Akıştaki olay sayısını yazan projeksiyon; istenirse hata verir.</summary>
    private sealed class CountingProjector(string schema) : IStreamProjector
    {
        public bool Fail { get; set; }

        public async Task ProjectAsync(ProjectionContext ctx, CancellationToken ct)
        {
            await using var cmd = new NpgsqlCommand($"""
                INSERT INTO {schema}.projection VALUES ($1, $2)
                ON CONFLICT (stream_id) DO UPDATE SET events = excluded.events
                """, ctx.Connection, ctx.Transaction);
            cmd.Parameters.AddWithValue(ctx.StreamId);
            cmd.Parameters.AddWithValue(ctx.Stream.Count);
            await cmd.ExecuteNonQueryAsync(ct);
            if (Fail) throw new InvalidOperationException("projeksiyon bozuk");
        }
    }

    private async Task<long> ScalarAsync(string sql, Guid stream)
    {
        await using var cmd = _ds.CreateCommand(sql.Replace("{s}", _schema));
        cmd.Parameters.AddWithValue(stream);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    [Fact]
    public async Task Beklenen_surumle_ekler_ve_sirayla_okur()
    {
        var store = new PostgresEventStore(_ds, _schema, Registry);
        var stream = Guid.NewGuid();

        var first = await store.AppendAsync(stream, 0, [New("a"), New("b")]);
        await store.AppendAsync(stream, 2, [New("c")]);

        first.Select(e => e.Version).ShouldBe([1, 2]);
        var read = await store.ReadStreamAsync(stream);
        read.Select(e => ((Noted)Registry.Deserialize(e)).Text).ShouldBe(["a", "b", "c"]);
        read[0].Metadata.ShouldBe(new EventMetadata(EventSources.Server, "veh-01", "op", "c-1"));
        read[0].OccurredAt.ShouldBe(T0);
        read[0].Payload.GetProperty("text").GetString().ShouldBe("a");
    }

    [Fact]
    public async Task Yanlis_beklenen_surum_eszamanlilik_hatasi_verir_ve_hicbir_sey_eklemez()
    {
        var store = new PostgresEventStore(_ds, _schema, Registry);
        var stream = Guid.NewGuid();
        await store.AppendAsync(stream, 0, [New("a")]);

        var ex = await Should.ThrowAsync<ConcurrencyException>(() => store.AppendAsync(stream, 0, [New("b"), New("c")]));

        ex.Expected.ShouldBe(0);
        ex.Actual.ShouldBe(1);
        (await store.ReadStreamAsync(stream)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Ayni_event_id_ile_olgu_iki_kez_eklenmez()
    {
        var store = new PostgresEventStore(_ds, _schema, Registry);
        var stream = Guid.NewGuid();
        var id = Guid.NewGuid();

        var first = await store.AppendFactAsync(stream, New("x", EventSources.Agent, id));
        var again = await store.AppendFactAsync(stream, New("x", EventSources.Agent, id));

        first.Appended.ShouldBeTrue();
        first.Event!.Version.ShouldBe(1);
        again.ShouldBe(FactAppendResult.Duplicate);
        (await ScalarAsync("SELECT count(*) FROM {s}.events WHERE stream_id = $1", stream)).ShouldBe(1);
    }

    [Fact]
    public async Task Esmanli_olgular_bosluksuz_ve_cakismasiz_surum_alir()
    {
        var store = new PostgresEventStore(_ds, _schema, Registry);
        var stream = Guid.NewGuid();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => store.AppendFactAsync(stream, New($"f{i}", EventSources.Agent))));

        (await store.ReadStreamAsync(stream)).Select(e => e.Version).ShouldBe(Enumerable.Range(1, 20));
    }

    [Fact]
    public async Task Projeksiyon_ayni_islemde_calisir_hata_verirse_olay_da_geri_alinir()
    {
        var projector = new CountingProjector(_schema);
        var store = new PostgresEventStore(_ds, _schema, Registry, projector);
        var stream = Guid.NewGuid();

        await store.AppendAsync(stream, 0, [New("a"), New("b")]);
        (await ScalarAsync("SELECT events FROM {s}.projection WHERE stream_id = $1", stream)).ShouldBe(2);

        projector.Fail = true;
        await Should.ThrowAsync<InvalidOperationException>(() => store.AppendFactAsync(stream, New("c", EventSources.Agent)));

        (await store.ReadStreamAsync(stream)).Count.ShouldBe(2);
        (await ScalarAsync("SELECT events FROM {s}.projection WHERE stream_id = $1", stream)).ShouldBe(2);
    }

    [Fact]
    public async Task Hepsini_okuma_global_sirayla_ve_ham_ekleme_yinelemeye_dayanikli()
    {
        var source = new PostgresEventStore(_ds, _schema, Registry);
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        await source.AppendAsync(s1, 0, [New("1")]);
        await source.AppendAsync(s2, 0, [New("2")]);
        await source.AppendAsync(s1, 1, [New("3")]);

        var all = (await source.ReadAllAsync(0, 1000)).Where(e => e.StreamId == s1 || e.StreamId == s2).ToList();
        all.Select(e => e.Payload.GetProperty("text").GetString()).ShouldBe(["1", "2", "3"]);
        (await source.ReadAllAsync(all[1].GlobalSeq, 1000)).ShouldContain(e => e.EventId == all[2].EventId);

        // Aynı olaylar başka bir örneğe (senkron) iki kez gelir: ikincisinde 0 eklenir
        var target = $"{_schema}_t"[..22];
        await using (var cmd = _ds.CreateCommand($"CREATE SCHEMA {target}; CREATE TABLE {target}.events (LIKE {_schema}.events INCLUDING ALL)"))
            await cmd.ExecuteNonQueryAsync();
        var cloud = new PostgresEventStore(_ds, target, Registry);
        (await cloud.AppendRawAsync(all)).ShouldBe(3);
        (await cloud.AppendRawAsync(all)).ShouldBe(0);
        (await cloud.ReadStreamAsync(s1)).Select(e => e.Version).ShouldBe([1, 2]);
    }

    [Theory]
    [InlineData("Missions")]
    [InlineData("a;drop")]
    [InlineData("")]
    public void Gecersiz_sema_adi_reddedilir(string schema) =>
        Should.Throw<ArgumentException>(() => new PostgresEventStore(_ds, schema, Registry));

    [Fact]
    public void Olay_govdesi_camel_case()
    {
        var json = Registry.Serialize(new Noted("x"));
        JsonDocument.Parse(json).RootElement.TryGetProperty("text", out _).ShouldBeTrue();
    }
}
