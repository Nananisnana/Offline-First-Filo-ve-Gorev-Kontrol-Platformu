using FleetControl.Contracts.Fleet;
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

    [Theory]
    [InlineData("veh-01", "vehicle:veh-01")]
    [InlineData("rep-01", "vehicle:rep-01")]
    public void Arac_grubu_adlandirmasi(string vehicleId, string group) =>
        FleetHub.VehicleGroup(vehicleId).ShouldBe(group);
}
