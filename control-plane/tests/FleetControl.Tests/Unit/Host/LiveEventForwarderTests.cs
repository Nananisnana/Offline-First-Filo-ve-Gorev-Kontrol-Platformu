using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Missions;
using FleetControl.Contracts.Sync;
using FleetControl.Host.Live;
using FleetControl.Tests.Fakes;

namespace FleetControl.Tests.Unit.Host;

public class LiveEventForwarderTests
{
    [Fact]
    public async Task Varlik_degisimi_filo_grubuna_itilir()
    {
        var live = new RecordingLivePush();
        var sut = new LiveEventForwarder(live);
        var e = new VehiclePresenceChanged("veh-01", false, DateTimeOffset.UnixEpoch, "lwt");

        await sut.HandleAsync(e, CancellationToken.None);

        live.Pushed.ShouldHaveSingleItem();
        live.Pushed[0].ShouldBe(("fleet", LiveMessages.VehiclePresenceChanged, (object)e));
    }

    [Fact]
    public async Task Gorev_durumu_filoya_komut_onayi_arac_grubuna_itilir()
    {
        var live = new RecordingLivePush();
        var sut = new LiveEventForwarder(live);
        var mission = new MissionStateChanged(Guid.NewGuid(), "veh-02", "running", 1, 5);
        var ack = new CommandAcknowledged(Guid.NewGuid(), "veh-02", "vehicle.stop", "executed", null, DateTimeOffset.UnixEpoch);

        await sut.HandleAsync(mission, CancellationToken.None);
        await sut.HandleAsync(ack, CancellationToken.None);

        live.Pushed.ShouldBe([
            ("fleet", LiveMessages.MissionStateChanged, (object)mission),
            ("vehicle:veh-02", LiveMessages.CommandAcknowledged, (object)ack),
        ]);
    }

    [Fact]
    public async Task Bulutta_senkron_toplusu_filoya_itilir_panel_sorgularini_yeniler()
    {
        var live = new RecordingLivePush();
        var sut = new LiveEventForwarder(live);
        var e = new SyncBatchApplied("telemetry", "field-01", 120, 100, 20);

        await sut.HandleAsync(e, CancellationToken.None);

        live.Pushed.ShouldBe([("fleet", LiveMessages.SyncBatchApplied, (object)e)]);
    }

    [Theory]
    [InlineData("veh-01", "vehicle:veh-01")]
    [InlineData("rep-01", "vehicle:rep-01")]
    public void Arac_grubu_adlandirmasi(string vehicleId, string group) =>
        FleetHub.VehicleGroup(vehicleId).ShouldBe(group);
}
