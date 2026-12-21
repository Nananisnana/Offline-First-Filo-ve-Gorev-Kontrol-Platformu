using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Domain;
using FleetControl.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetControl.Tests.Unit.Fleet;

public class VehicleStateServiceTests
{
    private sealed class InMemoryVehicles : IVehicleRepository
    {
        public Dictionary<string, Vehicle> Items { get; } = [];
        public int Saves { get; private set; }

        public Task<Vehicle?> FindAsync(string id, CancellationToken ct) => Task.FromResult(Items.GetValueOrDefault(id));
        public Task<IReadOnlyList<Vehicle>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Vehicle>>([.. Items.Values]);
        public void Add(Vehicle v) => Items[v.VehicleId] = v;
        public Task SaveChangesAsync(CancellationToken ct) { Saves++; return Task.CompletedTask; }
        public Task TouchLastSeenAsync(string id, DateTimeOffset at, CancellationToken ct) { Items[id].Seen(at); return Task.CompletedTask; }
    }

    private readonly InMemoryVehicles _repo = new();
    private readonly RecordingEventBus _bus = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));

    private VehicleStateService Service() => new(_repo, _bus, _clock, NullLogger<VehicleStateService>.Instance);

    private static VehicleStateReport Report(bool online) =>
        new(online, online ? null : "lwt", "0.1.0", online ? "sim" : null, online ? ["telemetry"] : [], 5, 0, 0);

    [Fact]
    public async Task Bilinmeyen_arac_otomatik_kaydedilir_ve_iki_olay_yayinlanir()
    {
        await Service().HandleAsync("veh-01", Report(online: true), CancellationToken.None);

        _repo.Items.ShouldContainKey("veh-01");
        _repo.Saves.ShouldBe(1);
        _bus.OfType<VehicleRegistered>().Single().Adapter.ShouldBe("sim");
        _bus.OfType<VehiclePresenceChanged>().Single().Online.ShouldBeTrue();
    }

    [Fact]
    public async Task Degisiklik_yoksa_olay_yayinlanmaz()
    {
        var service = Service();
        await service.HandleAsync("veh-01", Report(online: true), CancellationToken.None);
        _bus.Published.Clear();

        await service.HandleAsync("veh-01", Report(online: true), CancellationToken.None);

        _bus.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task Lwt_gelince_cevrimdisi_olayi_yayinlanir()
    {
        var service = Service();
        await service.HandleAsync("veh-01", Report(online: true), CancellationToken.None);
        _bus.Published.Clear();
        _clock.Advance(TimeSpan.FromSeconds(8));

        await service.HandleAsync("veh-01", Report(online: false), CancellationToken.None);

        var e = _bus.OfType<VehiclePresenceChanged>().Single();
        e.Online.ShouldBeFalse();
        e.Reason.ShouldBe("lwt");
        e.At.ShouldBe(_clock.UtcNow);
    }
}
