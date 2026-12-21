using System.Net;
using System.Text.Json;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>Görev uçları uçtan uca: REST + araçtan gelen olaylar + olay kaydı + okuma modeli + tekrar oynatma.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class MissionApiTests(PostgresFixture pg)
{
    private static readonly object[] Square =
    [
        new { x = 10.0, y = 5.0, depth = 1.0, speed = 1.0 },
        new { x = 40.0, y = 5.0, depth = 1.5, speed = 1.0 },
        new { x = 40.0, y = 20.0, depth = 1.0, speed = 1.0 },
        new { x = 10.0, y = 20.0, depth = 0.5, speed = 1.0 },
    ];

    private static async Task<Guid> CreateAsync(HttpClient client, string name = "Kare tarama")
    {
        using var response = await client.PostJsonAsync("/api/missions", new { name, waypoints = Square });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.JsonAsync()).GetProperty("mission").GetProperty("missionId").GetGuid();
    }

    private static async Task<JsonElement> MissionAsync(HttpClient client, Guid id) =>
        (await client.GetJsonAsync($"/api/missions/{id}")).GetProperty("mission");

    private static (Guid, string, long, object) Fact(string type, long at, Guid missionId, object? extra = null)
    {
        var data = extra is null
            ? (object)new { missionId }
            : JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(extra))!
                .Append(new KeyValuePair<string, object>("missionId", missionId)).ToDictionary();
        return (Guid.NewGuid(), type, at, data);
    }

    private static string TelemetryJson(string vehicleId, long baseTs, int count) => JsonSerializer.Serialize(new
    {
        v = 1, vehicleId, sentAt = baseTs,
        samples = Enumerable.Range(0, count).Select(i => new
        {
            seq = i + 1, ts = baseTs + i * 1000L,
            m = new { battery_pct = 90.0, depth_m = 1.0, heading_deg = 90.0, speed_mps = 1.0, pos_x = 10.0 + i * 0.5, pos_y = 5.0, temp_c = 35.0 },
        }),
    });

    [Fact]
    public async Task Tam_akis_olustur_ata_baslat_tamamla_ve_tekrar_oynat()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-m-full";
        await factory.RegisterVehicleAsync(vehicle);

        // Oluştur → Draft
        var id = await CreateAsync(client);
        var created = await client.GetJsonAsync($"/api/missions/{id}");
        created.GetProperty("mission").GetProperty("state").GetString().ShouldBe("draft");
        created.GetProperty("events").EnumerateArray().Single().GetProperty("type").GetString().ShouldBe("MissionCreated");

        // Draft'ta başlatılamaz → 409 (State deseni)
        using (var early = await client.PostJsonAsync($"/api/missions/{id}/start"))
        {
            early.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            var problem = await early.JsonAsync();
            problem.GetProperty("state").GetString().ShouldBe("draft");
            problem.GetProperty("operation").GetString().ShouldBe("start");
        }

        // Ata → 202 + araca mission.assign komutu
        using (var assign = await client.PostJsonAsync($"/api/missions/{id}/assign", new { vehicleId = vehicle }))
            assign.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var cmd = factory.Mqtt.Published.Last(p => p.Topic == $"fleet/{vehicle}/cmd");
        var envelope = JsonDocument.Parse(cmd.Payload).RootElement;
        envelope.GetProperty("v").GetInt32().ShouldBe(1);
        envelope.GetProperty("type").GetString().ShouldBe("mission.assign");
        envelope.GetProperty("args").GetProperty("missionId").GetGuid().ShouldBe(id);
        envelope.GetProperty("args").GetProperty("waypoints").GetArrayLength().ShouldBe(4);
        (envelope.GetProperty("expiresAt").GetInt64() - envelope.GetProperty("issuedAt").GetInt64()).ShouldBe(60_000);
        (await MissionAsync(client, id)).GetProperty("state").GetString().ShouldBe("assigned");

        // Araç kabul etti → Accepted; başlat → mission.start
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeMilliseconds();
        await factory.DeliverMqttAsync(vehicle, "events", EventsJson(vehicle, Fact("MissionAccepted", t0, id)));
        (await MissionAsync(client, id)).GetProperty("state").GetString().ShouldBe("accepted");
        using (var start = await client.PostJsonAsync($"/api/missions/{id}/start"))
            start.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        JsonDocument.Parse(factory.Mqtt.Published[^1].Payload).RootElement.GetProperty("type").GetString().ShouldBe("mission.start");

        // Araç ilerler: telemetri + görev olayları → Completed
        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, t0, 60));
        var progress = EventsJson(vehicle,
            Fact("MissionStarted", t0 + 10_000, id),
            Fact("WaypointReached", t0 + 20_000, id, new { index = 0 }),
            Fact("WaypointReached", t0 + 30_000, id, new { index = 1 }),
            Fact("WaypointReached", t0 + 40_000, id, new { index = 2 }),
            Fact("WaypointReached", t0 + 45_000, id, new { index = 3 }),
            Fact("MissionCompleted", t0 + 45_100, id));
        await factory.DeliverMqttAsync(vehicle, "events", progress);

        var done = await MissionAsync(client, id);
        done.GetProperty("state").GetString().ShouldBe("completed");
        done.GetProperty("currentWaypoint").GetInt32().ShouldBe(3);
        done.GetProperty("startedAt").GetDateTimeOffset().ToUnixTimeMilliseconds().ShouldBe(t0 + 10_000);
        done.GetProperty("finishedAt").GetDateTimeOffset().ToUnixTimeMilliseconds().ShouldBe(t0 + 45_100);
        var version = done.GetProperty("version").GetInt32();
        version.ShouldBe(9);

        // Broker aynı mesajı yeniden teslim etti: hiçbir şey değişmez
        await factory.DeliverMqttAsync(vehicle, "events", progress);
        (await MissionAsync(client, id)).GetProperty("version").GetInt32().ShouldBe(version);

        // Bittikten sonra gelen geçersiz olgu: kayda girer, durum değişmez, zaman çizelgesinde işaretli
        await factory.DeliverMqttAsync(vehicle, "events", EventsJson(vehicle, Fact("MissionPaused", t0 + 50_000, id)));
        var after = await client.GetJsonAsync($"/api/missions/{id}");
        after.GetProperty("mission").GetProperty("state").GetString().ShouldBe("completed");
        after.GetProperty("mission").GetProperty("version").GetInt32().ShouldBe(version + 1);
        var last = after.GetProperty("events").EnumerateArray().Last();
        last.GetProperty("type").GetString().ShouldBe("MissionPaused");
        last.GetProperty("applied").GetBoolean().ShouldBeFalse();
        last.GetProperty("source").GetString().ShouldBe("agent");

        using (var pause = await client.PostJsonAsync($"/api/missions/{id}/pause"))
            pause.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Tekrar oynatma: olaylar + görev penceresindeki örnekler (başlangıç-5 sn .. bitiş+5 sn)
        var replay = await EventuallyAsync(
            () => client.GetJsonAsync($"/api/missions/{id}/replay"),
            r => r.GetProperty("samples").GetArrayLength() >= 40, TimeSpan.FromSeconds(10));
        replay.GetProperty("events").GetArrayLength().ShouldBe(10);
        var samples = replay.GetProperty("samples").EnumerateArray()
            .Select(s => s.GetProperty("time").GetDateTimeOffset().ToUnixTimeMilliseconds()).ToList();
        samples.Count.ShouldBe(46); // başlangıç-5 sn (t0+5) .. bitiş+5 sn (t0+50,1), saniyede bir örnek
        samples.ShouldAllBe(t => t >= t0 + 5_000 && t <= t0 + 50_100);

        (await client.GetJsonAsync($"/api/missions?vehicleId={vehicle}")).EnumerateArray()
            .ShouldContain(m => m.GetProperty("missionId").GetGuid() == id);
        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(DISTINCT action) FROM identity.audit_entries WHERE target = $1 AND actor = 'operator@fleet.local'",
            $"mission:{id}")).ShouldBe(3); // create, assign, start
    }

    [Fact]
    public async Task Gorev_yalniz_mission_yetenegi_olan_bilinen_araca_atanir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        await factory.RegisterVehicleAsync("it-m-replay-only", "telemetry");
        var id = await CreateAsync(client);

        using (var r = await client.PostJsonAsync($"/api/missions/{id}/assign", new { vehicleId = "it-m-replay-only" }))
            r.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using (var r = await client.PostJsonAsync($"/api/missions/{id}/assign", new { vehicleId = "yok" }))
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MissionAsync(client, id)).GetProperty("state").GetString().ShouldBe("draft");
    }

    [Fact]
    public async Task Baska_aracin_ya_da_bilinmeyen_gorevin_olgusu_kayda_girmez()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        await factory.RegisterVehicleAsync("it-m-a");
        await factory.RegisterVehicleAsync("it-m-b");
        var id = await CreateAsync(client);
        (await client.PostJsonAsync($"/api/missions/{id}/assign", new { vehicleId = "it-m-a" })).Dispose();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await factory.DeliverMqttAsync("it-m-b", "events", EventsJson("it-m-b", Fact("MissionAccepted", now, id)));
        await factory.DeliverMqttAsync("it-m-a", "events", EventsJson("it-m-a", Fact("MissionAccepted", now, Guid.NewGuid())));

        var mission = await MissionAsync(client, id);
        mission.GetProperty("state").GetString().ShouldBe("assigned");
        mission.GetProperty("version").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Draft_iken_iptal_sunucuda_atanmisken_araca_da_iletilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        await factory.RegisterVehicleAsync("it-m-abort");

        var draft = await CreateAsync(client);
        using (var r = await client.PostJsonAsync($"/api/missions/{draft}/abort"))
        {
            r.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var body = await r.JsonAsync();
            body.GetProperty("outcome").GetString().ShouldBe("AbortedOnServer");
            body.GetProperty("cmdId").ValueKind.ShouldBe(JsonValueKind.Null);
        }
        (await MissionAsync(client, draft)).GetProperty("state").GetString().ShouldBe("aborted");
        using (var r = await client.PostJsonAsync($"/api/missions/{draft}/assign", new { vehicleId = "it-m-abort" }))
            r.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var assigned = await CreateAsync(client);
        (await client.PostJsonAsync($"/api/missions/{assigned}/assign", new { vehicleId = "it-m-abort" })).Dispose();
        using (var r = await client.PostJsonAsync($"/api/missions/{assigned}/abort", new { reason = "hava kötü" }))
            r.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        (await MissionAsync(client, assigned)).GetProperty("state").GetString().ShouldBe("aborted");
        var abort = JsonDocument.Parse(factory.Mqtt.Published[^1].Payload).RootElement;
        abort.GetProperty("type").GetString().ShouldBe("mission.abort");
        abort.GetProperty("args").GetProperty("reason").GetString().ShouldBe("hava kötü");
    }

    [Fact]
    public async Task Gecersiz_gorev_400_bilinmeyen_gorev_404()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();

        using (var r = await client.PostJsonAsync("/api/missions",
                   new { name = "dışarı", waypoints = new[] { new { x = 60.0, y = 5.0, depth = 1.0, speed = 1.0 } } }))
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var r = await client.PostJsonAsync("/api/missions", new { name = "boş", waypoints = Array.Empty<object>() }))
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync($"/api/missions/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostJsonAsync($"/api/missions/{Guid.NewGuid()}/start")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/missions?state=uçuyor")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
