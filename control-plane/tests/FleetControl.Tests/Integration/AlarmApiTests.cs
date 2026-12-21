using System.Net;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Araçtan gelen alarm olayları (FR-10/11): oluşma zamanı araçtaki an, yinelemeye dayanıklı kayıt, onay (UC-11),
/// temizleme, başka aracın alarmına dokunamama.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class AlarmApiTests(PostgresFixture pg)
{
    private static (Guid, string, long, object) Raised(Guid alarmId, long at, double value = 18.4) =>
        (Guid.NewGuid(), "AlarmRaised", at, new
        {
            alarmId, ruleId = "low-battery", severity = "warning", metric = "battery_pct", op = "<", value,
            threshold = 20, actions = new[] { "surface" },
        });

    private static (Guid, string, long, object) Cleared(Guid alarmId, long at) =>
        (Guid.NewGuid(), "AlarmCleared", at, new { alarmId, ruleId = "low-battery", reason = "condition_cleared", value = 25.0 });

    [Fact]
    public async Task Cevrimdisi_olusan_alarm_aractaki_zamaniyla_gorunur_ve_bir_kez_kaydedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-alarm-offline";
        await factory.RegisterVehicleAsync(vehicle);
        using var client = factory.CreateClientAs("viewer");
        var alarmId = Guid.NewGuid();
        var occurred = DateTimeOffset.UtcNow.AddMinutes(-5); // araç 5 dk önce, bağlantı yokken üretti
        var events = EventsJson(vehicle, Raised(alarmId, occurred.ToUnixTimeMilliseconds()));

        await factory.DeliverMqttAsync(vehicle, "events", events);
        await factory.DeliverMqttAsync(vehicle, "events", events); // bağlantı dönünce yeniden gönderim

        var list = await client.GetJsonAsync($"/api/alarms?vehicleId={vehicle}");
        var alarm = list.EnumerateArray().Single();
        alarm.GetProperty("alarmId").GetGuid().ShouldBe(alarmId);
        alarm.GetProperty("state").GetString().ShouldBe("raised");
        alarm.GetProperty("raisedAt").GetDateTimeOffset().ToUnixTimeMilliseconds().ShouldBe(occurred.ToUnixTimeMilliseconds());
        (alarm.GetProperty("receivedAt").GetDateTimeOffset() - occurred).ShouldBeGreaterThan(TimeSpan.FromMinutes(4));
        alarm.GetProperty("actions")[0].GetString().ShouldBe("surface");
        (await ScalarAsync(pg.ConnectionString, "SELECT count(*) FROM alarms.events WHERE stream_id = $1", alarmId)).ShouldBe(1);
    }

    [Fact]
    public async Task Operator_onaylar_ikinci_onay_409_temizleme_durumu_kapatir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-alarm-ack";
        await factory.RegisterVehicleAsync(vehicle);
        using var client = factory.CreateClient();
        var alarmId = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow.AddSeconds(-30).ToUnixTimeMilliseconds();
        await factory.DeliverMqttAsync(vehicle, "events", EventsJson(vehicle, Raised(alarmId, t0)));

        using var ack = await client.PostJsonAsync($"/api/alarms/{alarmId}/ack");
        ack.StatusCode.ShouldBe(HttpStatusCode.OK);
        var acked = await ack.JsonAsync();
        acked.GetProperty("state").GetString().ShouldBe("acknowledged");
        acked.GetProperty("acknowledgedBy").GetString().ShouldBe("operator@fleet.local");

        using var again = await client.PostJsonAsync($"/api/alarms/{alarmId}/ack");
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.JsonAsync()).GetProperty("state").GetString().ShouldBe("acknowledged");

        await factory.DeliverMqttAsync(vehicle, "events", EventsJson(vehicle, Cleared(alarmId, t0 + 20_000)));
        var detail = await client.GetJsonAsync($"/api/alarms/{alarmId}");
        detail.GetProperty("alarm").GetProperty("state").GetString().ShouldBe("cleared");
        detail.GetProperty("alarm").GetProperty("clearReason").GetString().ShouldBe("condition_cleared");
        detail.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("type").GetString())
            .ShouldBe(["AlarmRaised", "AlarmAcknowledged", "AlarmCleared"]);
        detail.GetProperty("events")[1].GetProperty("source").GetString().ShouldBe("server");
        // Ulaşma anı okuma modelinde ayrı tutulmaz: AlarmRaised olayının kayda girdiği an (yeniden kurulumda aynı kalır).
        detail.GetProperty("alarm").GetProperty("receivedAt").GetDateTimeOffset()
            .ShouldBe(detail.GetProperty("events")[0].GetProperty("recordedAt").GetDateTimeOffset());

        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'alarm.ack' AND target = $1", $"alarm:{alarmId}"))
            .ShouldBe(1);
        (await client.GetJsonAsync($"/api/alarms?state=open&vehicleId={vehicle}")).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Baska_aracin_alarmini_temizleyemez_bilinmeyen_alarm_onaylanamaz()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        await factory.RegisterVehicleAsync("it-alarm-owner");
        await factory.RegisterVehicleAsync("it-alarm-intruder");
        using var client = factory.CreateClient();
        var alarmId = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await factory.DeliverMqttAsync("it-alarm-owner", "events", EventsJson("it-alarm-owner", Raised(alarmId, t0)));

        await factory.DeliverMqttAsync("it-alarm-intruder", "events", EventsJson("it-alarm-intruder", Cleared(alarmId, t0 + 1)));

        (await client.GetJsonAsync($"/api/alarms/{alarmId}")).GetProperty("alarm").GetProperty("state").GetString()
            .ShouldBe("raised");
        (await client.PostJsonAsync($"/api/alarms/{Guid.NewGuid()}/ack")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/alarms?state=bozuk")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
