using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetControl.Modules.Fleet.Application;

namespace FleetControl.Tests.Integration;

[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class FleetStateTests(PostgresFixture pg)
{
    [Fact]
    public async Task Ilk_state_mesaji_araci_kaydeder_lwt_cevrimdisi_yapar_meta_veri_korunur()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-veh-state";

        await factory.DeliverMqttAsync(vehicle, "state", $$"""
            {"v":1,"vehicleId":"{{vehicle}}","online":true,"agentVersion":"0.1.0","adapter":"sim",
             "capabilities":["telemetry","mission","safe_action"],"lastSeq":1042,"pendingOutbox":0,"configVersion":0}
            """);

        var online = await client.GetFromJsonAsync<VehicleDto>($"/api/vehicles/{vehicle}", JsonSerializerOptions.Web);
        online!.Online.ShouldBeTrue();
        online.Status.ShouldBe("online");
        online.Capabilities.ShouldBe(["telemetry", "mission", "safe_action"]);
        online.LastSeq.ShouldBe(1042);

        await factory.DeliverMqttAsync(vehicle, "state", $$"""{"v":1,"vehicleId":"{{vehicle}}","online":false,"reason":"lwt"}""");

        var offline = await client.GetFromJsonAsync<VehicleDto>($"/api/vehicles/{vehicle}", JsonSerializerOptions.Web);
        offline!.Online.ShouldBeFalse();
        offline.Adapter.ShouldBe("sim");
        offline.Capabilities.Count.ShouldBe(3);

        var list = await client.GetFromJsonAsync<List<VehicleDto>>("/api/vehicles", JsonSerializerOptions.Web);
        list!.ShouldContain(v => v.VehicleId == vehicle);
        (await client.GetAsync("/api/vehicles/yok")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
