using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Telemetry.Application;
using FleetControl.Modules.Telemetry.Domain;
using FleetControl.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetControl.Tests.Unit.Telemetry;

public class TelemetryMessageMapperTests
{
    private static readonly MetricsDto M = new(77.2, 1.8, 92.1, 0.6, 12.3, 4.1, 41.0);

    private static TelemetryMessage Message(string vehicle = "veh-01", int v = 1, params long[] seqs) =>
        new(v, vehicle, 1766300000123, seqs.Select(s => new SampleDto(s, 1766299990000 + s, M)).ToList());

    [Fact]
    public void Ornekler_satirlara_cevrilir_ve_zaman_damgasi_aractakidir()
    {
        var rows = TelemetryMessageMapper.ToRows("veh-01", Message(seqs: [1042, 1043]));
        rows.Count.ShouldBe(2);
        rows[0].Seq.ShouldBe(1042);
        rows[0].Time.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1766299990000 + 1042));
        rows[0].BatteryPct.ShouldBe(77.2f);
    }

    [Fact]
    public void Konu_ile_yukteki_arac_kimligi_uyusmazsa_reddedilir() =>
        Should.Throw<InvalidDataException>(() => TelemetryMessageMapper.ToRows("veh-02", Message("veh-01", seqs: [1])));

    [Fact]
    public void Desteklenmeyen_sema_surumu_reddedilir() =>
        Should.Throw<InvalidDataException>(() => TelemetryMessageMapper.ToRows("veh-01", Message(v: 2, seqs: [1])));

    [Fact]
    public void Bos_ornek_listesi_reddedilir() =>
        Should.Throw<InvalidDataException>(() => TelemetryMessageMapper.ToRows("veh-01", Message(seqs: [])));
}

public class StoreTelemetryBatchTests
{
    private sealed class CountingStore : ITelemetryStore
    {
        public List<TelemetryRow> Rows { get; } = [];

        public Task<int> InsertAsync(IReadOnlyList<TelemetryRow> rows, CancellationToken ct)
        {
            var fresh = rows.Where(r => !Rows.Any(x => x.VehicleId == r.VehicleId && x.Seq == r.Seq)).ToList();
            Rows.AddRange(fresh);
            return Task.FromResult(fresh.Count);
        }
    }

    private static TelemetryRow Row(string v, long seq) =>
        new(v, seq, DateTimeOffset.FromUnixTimeSeconds(1766300000 + seq), 80, 1, 0, 0, 0, 0, 30);

    [Fact]
    public async Task Arac_basina_bir_olay_ve_son_ornekle_bir_canli_itme_uretir()
    {
        var store = new CountingStore();
        var live = new RecordingLivePush();
        var bus = new RecordingEventBus();
        var sut = new StoreTelemetryBatch(store, live, bus, NullLogger<StoreTelemetryBatch>.Instance);

        var inserted = await sut.HandleAsync([Row("veh-01", 1), Row("veh-02", 7), Row("veh-01", 2)], CancellationToken.None);

        inserted.ShouldBe(3);
        var events = bus.OfType<TelemetryStored>().OrderBy(e => e.VehicleId).ToList();
        events.Select(e => (e.VehicleId, e.Count, e.LastSeq)).ShouldBe([("veh-01", 2, 2L), ("veh-02", 1, 7L)]);
        live.Pushed.Count.ShouldBe(2);
        var tick = (VehicleTickMessage)live.Pushed.Single(p => p.Target == "vehicle:veh-01").Payload;
        tick.VehicleId.ShouldBe("veh-01"); // filo sayfası birden çok aracı dinler; mesaj kime ait olduğunu taşır
        tick.Point.Seq.ShouldBe(2);
    }

    [Fact]
    public async Task Canli_itme_bozulsa_da_veri_saklanir_ve_olay_yayinlanir()
    {
        var store = new CountingStore();
        var bus = new RecordingEventBus();
        var sut = new StoreTelemetryBatch(store, new RecordingLivePush { Fail = true }, bus,
            NullLogger<StoreTelemetryBatch>.Instance);

        await sut.HandleAsync([Row("veh-01", 1)], CancellationToken.None);

        store.Rows.Count.ShouldBe(1);
        bus.OfType<TelemetryStored>().ShouldHaveSingleItem();
    }
}
