using System.Text.Json;
using FleetControl.Modules.Missions.Domain;
using FleetControl.Modules.Missions.Infrastructure;
using FleetControl.SharedKernel.Messaging;

namespace FleetControl.Tests.Unit.Missions;

public class MissionEventMappingTests
{
    private static readonly Guid MissionId = Guid.Parse("6f1b5a8e-0000-4000-8000-000000000001");

    private static VehicleEvent Event(string type, string data) =>
        new(Guid.NewGuid(), 1, type, 1766916000000, JsonDocument.Parse(data).RootElement);

    [Fact]
    public void Arac_olayi_alan_olayina_cevrilir_ve_zamani_aractan_alir()
    {
        var ok = MissionEventsMqttHandler.TryMap(
            Event("WaypointReached", $$"""{"missionId":"{{MissionId}}","index":2}"""), out var id, out var fact, out _);

        ok.ShouldBeTrue();
        id.ShouldBe(MissionId);
        fact.ShouldBeOfType<WaypointReached>().Index.ShouldBe(2);
        fact.OccurredAt.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1766916000000));
    }

    [Fact]
    public void Iptal_nedeni_tasinir()
    {
        MissionEventsMqttHandler.TryMap(
            Event("MissionAborted", $$"""{"missionId":"{{MissionId}}","reason":"safe_action:surface"}"""),
            out _, out var fact, out _).ShouldBeTrue();
        fact.ShouldBeOfType<MissionAborted>().Reason.ShouldBe("safe_action:surface");
    }

    [Theory]
    [InlineData("MissionStarted", """{"index":1}""")]
    [InlineData("MissionStarted", """{"missionId":"bozuk"}""")]
    [InlineData("WaypointReached", """{"missionId":"6f1b5a8e-0000-4000-8000-000000000001"}""")]
    public void Eksik_ya_da_bozuk_veri_reddedilir(string type, string data)
    {
        MissionEventsMqttHandler.TryMap(Event(type, data), out _, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void Aractan_gelebilecek_tipler_sunucu_olaylarini_icermez()
    {
        MissionEventTypes.FromVehicle.ShouldNotContain(nameof(MissionCreated));
        MissionEventTypes.FromVehicle.ShouldNotContain(nameof(MissionAssigned));
        MissionEventTypes.FromVehicle.Count.ShouldBe(8);
        MissionEventTypes.FromVehicle.ShouldAllBe(t => MissionEventTypes.Registry.IsKnown(t));
    }
}
