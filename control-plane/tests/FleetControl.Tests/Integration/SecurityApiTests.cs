using System.Net;
using System.Net.Http.Headers;
using FleetControl.Contracts.Identity;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Kimlik ve yetki (FR-01, NFR-3, ADR-11): giriş, JWT, üç rol; viewer'ın değişiklik uçları 403 + denetim kaydı;
/// jetonsuz istek 401; denetim kaydı yalnız admin; anahtarsız senkron 401.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class SecurityApiTests(PostgresFixture pg)
{
    [Fact]
    public async Task Tohum_kullanici_giris_yapar_jetonla_me_doner()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var anon = factory.CreateAnonymousClient();

        using var login = await anon.PostJsonAsync("/api/auth/login",
            new { email = " Operator@Fleet.Local ", password = FleetApiFactory.OperatorPassword });

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await login.JsonAsync();
        body.GetProperty("role").GetString().ShouldBe(Roles.Operator);
        body.GetProperty("email").GetString().ShouldBe("operator@fleet.local");
        body.GetProperty("expiresAt").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddHours(1));

        using var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        var me = await client.GetJsonAsync("/api/me");
        me.GetProperty("email").GetString().ShouldBe("operator@fleet.local");
        me.GetProperty("role").GetString().ShouldBe(Roles.Operator);
        me.GetProperty("userId").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Yanlis_parola_ve_bilinmeyen_kullanici_401_ve_denetim_kaydi()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var anon = factory.CreateAnonymousClient();
        var before = await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'auth.login_failed' AND actor = 'viewer@fleet.local'");

        (await anon.PostJsonAsync("/api/auth/login", new { email = "viewer@fleet.local", password = "yanlis" }))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.PostJsonAsync("/api/auth/login", new { email = "kimse@fleet.local", password = "x" }))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.PostJsonAsync("/api/auth/login", new { email = "", password = "" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'auth.login_failed' AND actor = 'viewer@fleet.local'"))
            .ShouldBe(before + 1);
    }

    [Fact]
    public async Task Jetonsuz_istek_401_saglik_sistem_bilgisi_ve_api_belgesi_acik()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var anon = factory.CreateAnonymousClient();

        (await anon.GetAsync("/api/vehicles")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.GetAsync("/api/alarms")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.PostJsonAsync("/api/missions", new { name = "x", waypoints = Array.Empty<object>() }))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anon.GetAsync("/api/system/info")).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var openApi = await anon.GetAsync("/swagger/v1/swagger.json");
        openApi.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await openApi.Content.ReadAsStringAsync()).ShouldContain("\"bearer\"");

        anon.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "bozuk.jeton.degeri");
        (await anon.GetAsync("/api/vehicles")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Viewer_okur_ama_bes_degisiklik_ucunda_403_alir_ve_her_biri_denetim_kaydina_yazilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-sec-viewer";
        await factory.RegisterVehicleAsync(vehicle);
        var email = $"viewer-{Guid.NewGuid():N}@fleet.local";
        using var viewer = factory.CreateClientAs(Roles.Viewer, email);

        (await viewer.GetAsync("/api/vehicles")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await viewer.GetAsync("/api/rules")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var attempts = new (string Url, object Body)[]
        {
            ("/api/missions", new { name = "izinsiz", waypoints = new[] { new { x = 1, y = 1, depth = 1, speed = 0.5 } } }),
            ($"/api/missions/{Guid.NewGuid()}/start", new { }),
            ($"/api/vehicles/{vehicle}/commands", new { type = "vehicle.stop" }),
            ("/api/rules", new { id = "izinsiz", metric = "battery_pct", op = "<", threshold = 50 }),
            ($"/api/alarms/{Guid.NewGuid()}/ack", new { }),
        };
        foreach (var (url, body) in attempts)
            (await viewer.PostJsonAsync(url, body)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, url);

        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'access.denied' AND actor = $1", email))
            .ShouldBe(attempts.Length);
        (await ScalarAsync(pg.ConnectionString, "SELECT count(*) FROM alarms.rules WHERE rule_id = 'izinsiz'")).ShouldBe(0);
    }

    [Fact]
    public async Task Denetim_kaydi_yalniz_admin()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var op = factory.CreateClientAs(Roles.Operator);
        using var admin = factory.CreateClientAs(Roles.Admin);

        (await op.GetAsync("/api/audit")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var entries = await admin.GetJsonAsync("/api/audit?limit=5&action=access.denied");
        entries.GetArrayLength().ShouldBeGreaterThan(0); // az önceki operatör denemesi
        entries[0].GetProperty("action").GetString().ShouldBe("access.denied");
        entries[0].GetProperty("target").GetString().ShouldBe("GET /api/audit");
    }

    [Fact]
    public async Task Anahtarsiz_senkron_401_saha_orneginde_gecerli_anahtar_409()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var anon = factory.CreateAnonymousClient();

        (await anon.PostJsonAsync("/api/sync/batches", new { stream = "telemetry" })).StatusCode
            .ShouldBe(HttpStatusCode.Unauthorized);
        anon.DefaultRequestHeaders.Add("X-Api-Key", "yanlis-anahtar");
        (await anon.PostJsonAsync("/api/sync/batches", new { stream = "telemetry" })).StatusCode
            .ShouldBe(HttpStatusCode.Unauthorized);

        using var keyed = factory.CreateAnonymousClient();
        keyed.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.SyncKey);
        (await keyed.PostJsonAsync("/api/sync/batches", new { stream = "telemetry" })).StatusCode
            .ShouldBe(HttpStatusCode.Conflict);
    }
}
