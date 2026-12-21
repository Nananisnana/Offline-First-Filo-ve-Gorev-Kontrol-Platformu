using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace FleetControl.Tests.Integration;

[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class HostStartupTests(PostgresFixture pg)
{
    [Fact]
    public async Task Acilista_her_modulun_semasi_olusur_ve_hazir_ucu_200_doner()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();

        (await client.GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var conn = new NpgsqlConnection(pg.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.schemata " +
            "WHERE schema_name IN ('fleet','telemetry','missions','alarms','identity','sync')", conn);
        ((long)(await cmd.ExecuteScalarAsync())!).ShouldBe(6);
    }

    [Fact]
    public async Task Sistem_bilgisi_modu_ve_ornek_kimligini_doner()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString, mode: "cloud");
        using var client = factory.CreateClient();

        var info = await client.GetFromJsonAsync<JsonElement>("/api/system/info");
        info.GetProperty("mode").GetString().ShouldBe("cloud");
        info.GetProperty("instanceId").GetString().ShouldBe("cloud-test");
        info.GetProperty("modules").GetArrayLength().ShouldBe(6);
    }
}
