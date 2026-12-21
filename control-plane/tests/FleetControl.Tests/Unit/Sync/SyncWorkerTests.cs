using System.Text.Json;
using FleetControl.Contracts.Sync;
using FleetControl.Modules.Sync.Application;
using FleetControl.Modules.Sync.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetControl.Tests.Unit.Sync;

/// <summary>Senkron turu (ADR-07): imleç yalnız bulut onaylayınca ilerler; hata turu durdurur; dolu toplu boşaltılır.</summary>
public class SyncWorkerTests
{
    private static readonly SyncOptions Options = new("http://cloud", "k", TimeSpan.FromSeconds(15), 0, 3, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Imlecten_sonrasini_gonderir_ve_imleci_ilerletir()
    {
        var source = new SeqSource("telemetry", total: 2);
        var (worker, state, transport) = Create(source);

        var result = await worker.RunOnceAsync(CancellationToken.None);

        transport.Sent.Count.ShouldBe(1);
        transport.Sent[0].FromSeq.ShouldBe(0);
        transport.Sent[0].ToSeq.ShouldBe(2);
        state.Cursors["telemetry"].ShouldBe(2);
        result.Items.ShouldBe(2);

        // İkinci tur: yeni kayıt yok → hiçbir şey gönderilmez
        await worker.RunOnceAsync(CancellationToken.None);
        transport.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Dolu_toplu_varsa_ayni_turda_bosaltir()
    {
        var source = new SeqSource("telemetry", total: 7); // MaxBatch = 3 → 3 + 3 + 1
        var (worker, state, transport) = Create(source);

        await worker.RunOnceAsync(CancellationToken.None);

        transport.Sent.Select(b => (b.FromSeq, b.ToSeq)).ShouldBe([(0L, 3L), (3L, 6L), (6L, 7L)]);
        state.Cursors["telemetry"].ShouldBe(7);
    }

    [Fact]
    public async Task Gonderim_basarisizsa_imlec_yerinde_kalir_hata_kaydedilir_ve_tur_durur()
    {
        var first = new SeqSource("vehicles", total: 1);
        var second = new SeqSource("telemetry", total: 5);
        var (worker, state, transport) = Create(first, second);
        transport.Fail = true;

        var ex = await Should.ThrowAsync<SyncRunException>(() => worker.RunOnceAsync(CancellationToken.None));

        ex.Stream.ShouldBe("vehicles");
        state.Cursors.ShouldNotContainKey("vehicles");
        state.Errors["vehicles"].ShouldContain("bulut kapalı");
        second.Reads.ShouldBe(0); // tur durdu: ikinci akış denenmedi

        // Bulut açılınca aynı aralık baştan gönderilir (alıcı yinelemeleri atlar)
        transport.Fail = false;
        await worker.RunOnceAsync(CancellationToken.None);
        transport.Sent[0].FromSeq.ShouldBe(0);
        state.Cursors["vehicles"].ShouldBe(1);
        state.Cursors["telemetry"].ShouldBe(5);
    }

    [Fact]
    public async Task Kayitli_imlecten_devam_eder()
    {
        var source = new SeqSource("mission-events", total: 10);
        var (worker, state, transport) = Create(source);
        state.Cursors["mission-events"] = 8;

        await worker.RunOnceAsync(CancellationToken.None);

        transport.Sent.Single().FromSeq.ShouldBe(8);
        transport.Sent.Single().Items.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(5, 16)]
    [InlineData(6, 30)]
    [InlineData(100, 30)]
    public void Hata_sonrasi_bekleme_ustel_artar_ve_30_snde_kalir(int failures, double seconds) =>
        SyncBackoff.Delay(failures, SyncLimits.MaxBackoff).TotalSeconds.ShouldBe(seconds);

    [Fact]
    public void Bulut_adresi_yoksa_senkron_kapali()
    {
        (Options with { CloudUrl = "" }).Enabled.ShouldBeFalse();
        (Options with { CloudUrl = null }).Enabled.ShouldBeFalse();
        Options.Enabled.ShouldBeTrue();
    }

    private static (SyncWorker, MemoryState, MemoryTransport) Create(params ISyncSource[] sources)
    {
        var state = new MemoryState();
        var transport = new MemoryTransport();
        return (new SyncWorker(sources, state, transport, Options, NullLogger<SyncWorker>.Instance), state, transport);
    }

    /// <summary>1..total sıra numaralı kayıtları olan imleçli akış.</summary>
    private sealed class SeqSource(string stream, long total) : ISyncSource
    {
        public int Reads { get; private set; }
        public string Stream => stream;

        public Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct)
        {
            Reads++;
            var seqs = Enumerable.Range(1, (int)total).Select(i => (long)i).Where(s => s > request.AfterSeq).Take(request.Max).ToList();
            return Task.FromResult(seqs.Count == 0
                ? SyncBatch.Empty(stream, request.AfterSeq)
                : new SyncBatch(stream, request.AfterSeq, seqs[^1], [.. seqs.Select(s => JsonSerializer.SerializeToElement(new { seq = s }))]));
        }

        public Task<long> PendingAsync(long afterSeq, CancellationToken ct) => Task.FromResult(Math.Max(0, total - afterSeq));
    }

    private sealed class MemoryTransport : ISyncTransport
    {
        public bool Fail { get; set; }
        public List<SyncBatch> Sent { get; } = [];

        public Task<SyncResult> SendAsync(SyncBatch batch, CancellationToken ct)
        {
            if (Fail) throw new SyncTransportException("bulut kapalı");
            Sent.Add(batch);
            return Task.FromResult(new SyncResult(batch.Items.Count, 0));
        }
    }

    private sealed class MemoryState : ISyncStateStore
    {
        public Dictionary<string, long> Cursors { get; } = [];
        public Dictionary<string, string> Errors { get; } = [];

        public Task<IReadOnlyDictionary<string, SyncCursor>> GetCursorsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, SyncCursor>>(
                Cursors.ToDictionary(kv => kv.Key, kv => new SyncCursor(kv.Key, kv.Value, null, null, null)));

        public Task SaveSuccessAsync(string stream, long lastSeq, CancellationToken ct)
        {
            Cursors[stream] = lastSeq;
            Errors.Remove(stream);
            return Task.CompletedTask;
        }

        public Task SaveErrorAsync(string stream, string error, CancellationToken ct)
        {
            Errors[stream] = error;
            return Task.CompletedTask;
        }

        public Task RecordInboundAsync(string stream, string instanceId, long toSeq, SyncResult result, CancellationToken ct) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<SyncInbound>> GetInboundAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SyncInbound>>([]);
    }
}
