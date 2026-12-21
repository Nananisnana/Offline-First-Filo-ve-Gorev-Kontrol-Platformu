using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>Kural CRUD (UC-09): doğrulama, sürüm artışı, retained <c>config</c> yayını, denetim kaydı.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class RuleApiTests(PostgresFixture pg)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static object Rule(string id, double threshold = 30) => new
    {
        id, metric = "battery_pct", op = "<", threshold, forSeconds = 5, cooldownSeconds = 120, severity = "critical",
        actions = new object[] { new { type = "raise_alarm" }, new { type = "safe_action", action = "surface" } },
    };

    [Fact]
    public async Task Varsayilan_kural_tohumlanmistir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClientAs("viewer");

        var rules = await client.GetJsonAsync("/api/rules");
        rules.GetProperty("configVersion").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        var low = rules.GetProperty("rules").EnumerateArray().Single(r => r.GetProperty("id").GetString() == "low-battery");
        low.GetProperty("threshold").GetDouble().ShouldBe(20);
        low.GetProperty("forSeconds").GetInt32().ShouldBe(10);
        low.GetProperty("actions")[1].GetProperty("action").GetString().ShouldBe("surface");
    }

    [Fact]
    public async Task Kural_olusturulur_surum_artar_ve_araclara_retained_yayinlanir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-rule-pub";
        await factory.RegisterVehicleAsync(vehicle);
        using var client = factory.CreateClient();
        var before = (await client.GetJsonAsync("/api/rules")).GetProperty("configVersion").GetInt32();
        var ruleId = $"it-{Guid.NewGuid():N}"[..20];

        using var created = await client.PostJsonAsync("/api/rules", Rule(ruleId));

        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await created.JsonAsync();
        body.GetProperty("configVersion").GetInt32().ShouldBe(before + 1);
        body.GetProperty("rule").GetProperty("severity").GetString().ShouldBe("critical");

        var published = await EventuallyAsync(
            () => Task.FromResult(factory.Mqtt.Published.LastOrDefault(p =>
                p.Topic == $"fleet/{vehicle}/config" && p.Payload.Contains(ruleId))),
            p => p.Topic is not null, Wait);
        published.Retain.ShouldBeTrue();
        var config = JsonDocument.Parse(published.Payload).RootElement;
        config.GetProperty("v").GetInt32().ShouldBe(1);
        config.GetProperty("configVersion").GetInt32().ShouldBeGreaterThanOrEqualTo(before + 1);
        var rule = config.GetProperty("rules").EnumerateArray().Single(r => r.GetProperty("id").GetString() == ruleId);
        rule.GetProperty("cooldownSeconds").GetInt32().ShouldBe(120);

        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'rule.create' AND target = $1 AND actor = 'operator@fleet.local'",
            $"rule:{ruleId}")).ShouldBe(1);
    }

    [Fact]
    public async Task Guncelleme_ve_silme_surumu_artirir_devre_disi_kural_araca_gitmez()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        var ruleId = $"it-{Guid.NewGuid():N}"[..20];
        (await client.PostJsonAsync("/api/rules", Rule(ruleId))).EnsureSuccessStatusCode();

        using var updated = await client.PutAsJsonAsync($"/api/rules/{ruleId}", new
        {
            metric = "depth_m", op = ">=", threshold = 4.5, enabled = false,
        }, Json);
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var u = await updated.JsonAsync();
        u.GetProperty("rule").GetProperty("metric").GetString().ShouldBe("depth_m");
        u.GetProperty("rule").GetProperty("enabled").GetBoolean().ShouldBeFalse();
        u.GetProperty("rule").GetProperty("actions")[0].GetProperty("type").GetString().ShouldBe("raise_alarm");

        using var deleted = await client.DeleteAsync($"/api/rules/{ruleId}");
        deleted.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await deleted.JsonAsync()).GetProperty("configVersion").GetInt32()
            .ShouldBe(u.GetProperty("configVersion").GetInt32() + 1);
        (await client.GetAsync($"/api/rules/{ruleId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Gecersiz_kural_400_alan_adlariyla_ayni_kimlik_409_olmayan_404()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();

        using var invalid = await client.PostJsonAsync("/api/rules", new
        {
            id = "Kötü Kimlik", metric = "altitude", op = "<", threshold = 1,
            actions = new object[] { new { type = "safe_action" } },
        });
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await invalid.JsonAsync()).GetProperty("errors");
        errors.TryGetProperty("id", out _).ShouldBeTrue();
        errors.TryGetProperty("metric", out _).ShouldBeTrue();
        errors.TryGetProperty("actions[0].action", out _).ShouldBeTrue();

        (await client.PostJsonAsync("/api/rules", Rule("low-battery"))).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await client.PutAsJsonAsync("/api/rules/yok-boyle", Rule("yok-boyle"), Json)).StatusCode
            .ShouldBe(HttpStatusCode.NotFound);
        (await client.DeleteAsync("/api/rules/yok-boyle")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Yeni_kaydolan_arac_kural_kumesini_hemen_alir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        _ = factory.CreateClient(); // sunucuyu ve yayın servisini başlat
        var vehicle = $"it-new-{Guid.NewGuid():N}"[..16];

        await factory.RegisterVehicleAsync(vehicle);

        var published = await EventuallyAsync(
            () => Task.FromResult(factory.Mqtt.Published.Any(p => p.Topic == $"fleet/{vehicle}/config" && p.Retain)),
            ok => ok, Wait);
        published.ShouldBeTrue();
    }
}
