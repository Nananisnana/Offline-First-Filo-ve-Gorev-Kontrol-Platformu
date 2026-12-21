using System.Net;
using FleetControl.Contracts.Sync;
using FleetControl.Modules.Sync.Application;
using FleetControl.Modules.Sync.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Saha → bulut senkronu (ADR-07, NFR-4) uçtan uca: iki ayrı veritabanı (saha = ortak test veritabanı, bulut = bu
/// test için açılan yeni veritabanı), iki kontrol düzlemi örneği. Saha örneğinin HTTP istemcisi bulutun bellek içi
/// test sunucusuna bağlanır; gerçek <c>HttpSyncTransport</c>, gerçek uç, gerçek alıcılar çalışır.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class SyncApiTests(PostgresFixture pg)
{
    private static readonly object[] Waypoints = [new { x = 1.0, y = 2.0, depth = 0.5, speed = 1.0 }];

    [Fact]
    public async Task Ayni_toplu_iki_kez_gelirse_ikincisi_tamamen_yineleme_sayilir_ve_okuma_modeli_bulutta_kurulur()
    {
        await using var field = new FleetApiFactory(pg.ConnectionString);
        await using var cloud = new FleetApiFactory(await CreateCloudDatabaseAsync(), "cloud");
        var source = field.Services.GetServices<ISyncSource>().Single(s => s.Stream == "mission-events");
        var before = await ScalarAsync(pg.ConnectionString, "SELECT coalesce(max(global_seq), 0) FROM missions.events");

        var missionId = await CreateMissionAsync(field.CreateClient(), "Senkron görevi");
        var batch = await source.ReadAsync(new SyncReadRequest(before, 100, 0), CancellationToken.None);
        batch.Items.Count.ShouldBeGreaterThanOrEqualTo(1);

        using var keyed = KeyedClient(cloud);
        var first = await (await keyed.PostJsonAsync("/api/sync/batches", Body(batch))).JsonAsync();
        var second = await (await keyed.PostJsonAsync("/api/sync/batches", Body(batch))).JsonAsync();

        first.GetProperty("accepted").GetInt32().ShouldBe(batch.Items.Count);
        first.GetProperty("duplicates").GetInt32().ShouldBe(0);
        second.GetProperty("accepted").GetInt32().ShouldBe(0);
        second.GetProperty("duplicates").GetInt32().ShouldBe(batch.Items.Count);

        // Projeksiyon bulutta aynı işlemde çalıştı: görev okuma modelinde
        var mission = (await cloud.CreateClientAs("viewer").GetJsonAsync($"/api/missions/{missionId}")).GetProperty("mission");
        mission.GetProperty("name").GetString().ShouldBe("Senkron görevi");
        mission.GetProperty("state").GetString().ShouldBe("draft");

        var status = await cloud.CreateClientAs("viewer").GetJsonAsync("/api/sync/status");
        status.GetProperty("mode").GetString().ShouldBe("cloud");
        var inbound = status.GetProperty("inbound").EnumerateArray().Single(i => i.GetProperty("stream").GetString() == "mission-events");
        inbound.GetProperty("instanceId").GetString().ShouldBe("field-test");
        inbound.GetProperty("batches").GetInt64().ShouldBe(2);
        inbound.GetProperty("totalDuplicates").GetInt64().ShouldBe(batch.Items.Count);
    }

    [Fact]
    public async Task Kararlilik_penceresindeki_olaylar_bu_turda_okunmaz()
    {
        await using var field = new FleetApiFactory(pg.ConnectionString);
        var source = field.Services.GetServices<ISyncSource>().Single(s => s.Stream == "mission-events");
        var before = await ScalarAsync(pg.ConnectionString, "SELECT coalesce(max(global_seq), 0) FROM missions.events");
        await CreateMissionAsync(field.CreateClient());

        (await source.ReadAsync(new SyncReadRequest(before, 100, 3600), CancellationToken.None)).Items.ShouldBeEmpty();
        (await source.ReadAsync(new SyncReadRequest(before, 100, 0), CancellationToken.None)).Items.ShouldNotBeEmpty();
        (await source.PendingAsync(before, CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task Bulut_salt_okunur_degisiklik_409_okuma_ve_giris_acik()
    {
        await using var cloud = new FleetApiFactory(await CreateCloudDatabaseAsync(), "cloud");
        using var op = cloud.CreateClientAs("operator");
        using var admin = cloud.CreateClientAs("admin");

        (await op.PostJsonAsync("/api/missions", new { name = "x", waypoints = Waypoints })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await admin.DeleteAsync("/api/rules/low-battery")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await op.PostJsonAsync("/api/vehicles/v1/commands", new { type = "vehicle.ping" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await op.GetAsync("/api/missions")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetAsync("/api/rules")).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var anon = cloud.CreateAnonymousClient();
        (await anon.PostJsonAsync("/api/missions", new { name = "x", waypoints = Waypoints })).StatusCode
            .ShouldBe(HttpStatusCode.Unauthorized); // kimlik doğrulama filtreden önce
        (await anon.PostJsonAsync("/api/auth/login", new { email = "operator@fleet.local", password = FleetApiFactory.OperatorPassword }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await op.PostJsonAsync("/api/sync/run")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Bozuk_ya_da_bilinmeyen_toplu_400()
    {
        await using var cloud = new FleetApiFactory(await CreateCloudDatabaseAsync(), "cloud");
        using var keyed = KeyedClient(cloud);

        (await keyed.PostJsonAsync("/api/sync/batches", new { instanceId = "f", stream = "yok", items = Array.Empty<object>() }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await keyed.PostJsonAsync("/api/sync/batches", new { instanceId = "f", stream = "telemetry", items = new[] { new { foo = 1 } } }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await keyed.PostJsonAsync("/api/sync/batches", new { stream = "telemetry", items = Array.Empty<object>() }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await keyed.PostJsonAsync("/api/sync/batches", new { instanceId = "f", stream = "mission-events", items = new[] { new { eventId = Guid.NewGuid() } } }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Saha_senkronu_kapaliyken_durum_bildirir_ve_tur_baslatilamaz()
    {
        await using var field = new FleetApiFactory(pg.ConnectionString);
        using var op = field.CreateClientAs("operator");

        var status = await op.GetJsonAsync("/api/sync/status");
        status.GetProperty("mode").GetString().ShouldBe("field");
        status.GetProperty("enabled").GetBoolean().ShouldBeFalse();
        status.GetProperty("streams").EnumerateArray().Select(s => s.GetProperty("stream").GetString())
            .ShouldBe(["vehicles", "telemetry", "mission-events", "alarm-events", "rules"], ignoreOrder: true);
        (await op.PostJsonAsync("/api/sync/run")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Saha_turu_butun_akislari_buluta_tasir_ikinci_tur_bos_gecer_yeniden_gonderim_yineleme_olur()
    {
        var cloudConn = await CreateCloudDatabaseAsync();
        await using var cloud = new FleetApiFactory(cloudConn, "cloud");
        _ = cloud.Server; // bulut önce ayağa kalksın
        await using var field = new FleetApiFactory(pg.ConnectionString, settings: new Dictionary<string, string>
        {
            ["Sync:CloudUrl"] = "http://cloud.test/",
            ["Sync:ApiKey"] = FleetApiFactory.SyncKey,
            ["Sync:SettleSeconds"] = "0",
            ["Sync:IntervalSeconds"] = "3600",
        }, testServices: s => s.AddHttpClient(HttpSyncTransport.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => cloud.Server.CreateHandler()));

        var vehicle = $"sync-{Guid.NewGuid():N}"[..14];
        await field.RegisterVehicleAsync(vehicle);
        await InsertTelemetryAsync(pg.ConnectionString, vehicle, 3);
        using var op = field.CreateClient();
        var missionId = await CreateMissionAsync(op, "Uçtan uca senkron");
        var ruleId = $"sync-{Guid.NewGuid():N}"[..16];
        (await op.PostJsonAsync("/api/rules", new
        {
            id = ruleId, metric = "depth_m", op = ">", threshold = 9.5, forSeconds = 0, cooldownSeconds = 60,
            severity = "info", actions = new object[] { new { type = "raise_alarm" } },
        })).StatusCode.ShouldBe(HttpStatusCode.Created);

        var worker = field.Services.GetRequiredService<SyncWorker>();
        await worker.RunOnceAsync(CancellationToken.None);

        using var viewer = cloud.CreateClientAs("viewer");
        var v = await viewer.GetJsonAsync($"/api/vehicles/{vehicle}");
        v.GetProperty("adapter").GetString().ShouldBe("sim");
        v.GetProperty("capabilities").GetArrayLength().ShouldBe(3);
        (await ScalarAsync(cloudConn, "SELECT count(*) FROM telemetry.samples WHERE vehicle_id = $1", vehicle)).ShouldBe(3);
        // received_at sahadakiyle aynı (yakınsama ölçümü buna dayanır)
        const string receivedSql = "SELECT (extract(epoch FROM sum(received_at - '2000-01-01')) * 1000)::bigint FROM telemetry.samples WHERE vehicle_id = $1";
        (await ScalarAsync(cloudConn, receivedSql, vehicle)).ShouldBe(await ScalarAsync(pg.ConnectionString, receivedSql, vehicle));
        (await viewer.GetJsonAsync($"/api/missions/{missionId}")).GetProperty("mission").GetProperty("name").GetString()
            .ShouldBe("Uçtan uca senkron");
        (await viewer.GetJsonAsync("/api/rules")).GetProperty("rules").EnumerateArray()
            .ShouldContain(r => r.GetProperty("id").GetString() == ruleId);

        // İkinci tur: değişiklik yok → gönderilecek bir şey yok, bekleyen sıfır
        (await worker.RunOnceAsync(CancellationToken.None)).Items.ShouldBe(0);
        var status = await op.GetJsonAsync("/api/sync/status");
        status.GetProperty("enabled").GetBoolean().ShouldBeTrue();
        status.GetProperty("pendingTotal").GetInt64().ShouldBe(0);

        // En az bir kez teslim: imleç geri alınıp aynı aralık yeniden gönderilir → bulutta çift kayıt yok
        await using (var ds = NpgsqlDataSource.Create(pg.ConnectionString))
        await using (var reset = ds.CreateCommand(
                         "UPDATE sync.cursors SET last_seq = (SELECT min(ingest_seq) - 1 FROM telemetry.samples WHERE vehicle_id = $1) WHERE stream = 'telemetry'"))
        {
            reset.Parameters.AddWithValue(vehicle);
            await reset.ExecuteNonQueryAsync();
        }

        var resent = await worker.RunOnceAsync(CancellationToken.None);
        var telemetry = resent.Streams.Single(s => s.Stream == "telemetry");
        telemetry.Items.ShouldBeGreaterThanOrEqualTo(3);
        telemetry.Accepted.ShouldBe(0);
        telemetry.Duplicates.ShouldBe(telemetry.Items);
        (await ScalarAsync(cloudConn, "SELECT count(*) FROM telemetry.samples WHERE vehicle_id = $1", vehicle)).ShouldBe(3);
    }

    // --- yardımcılar ---

    private async Task<string> CreateCloudDatabaseAsync()
    {
        var name = $"fleet_cloud_{Guid.NewGuid():N}"[..24];
        await using (var ds = NpgsqlDataSource.Create(pg.ConnectionString))
        await using (var cmd = ds.CreateCommand($"CREATE DATABASE {name}"))
            await cmd.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(pg.ConnectionString) { Database = name }.ConnectionString;
    }

    private static HttpClient KeyedClient(FleetApiFactory cloud)
    {
        var client = cloud.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.SyncKey);
        return client;
    }

    private static object Body(SyncBatch b) =>
        new { instanceId = "field-test", stream = b.Stream, fromSeq = b.FromSeq, toSeq = b.ToSeq, items = b.Items };

    private static async Task<Guid> CreateMissionAsync(HttpClient client, string name = "Senkron")
    {
        using var response = await client.PostJsonAsync("/api/missions", new { name, waypoints = Waypoints });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.JsonAsync()).GetProperty("mission").GetProperty("missionId").GetGuid();
    }

    private static async Task InsertTelemetryAsync(string connectionString, string vehicle, int count)
    {
        await using var ds = NpgsqlDataSource.Create(connectionString);
        await using var cmd = ds.CreateCommand("""
            INSERT INTO telemetry.samples (vehicle_id, seq, time, battery_pct, depth_m, heading_deg, speed_mps, pos_x, pos_y, temp_c)
            SELECT $1, s, now() - make_interval(secs => $2 - s), 90, 1, 0, 1, s, 0, 20 FROM generate_series(1, $2) s
            """);
        cmd.Parameters.AddWithValue(vehicle);
        cmd.Parameters.AddWithValue(count);
        await cmd.ExecuteNonQueryAsync();
    }
}
