using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FleetControl.Tests.Integration;

[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class DataDroppedTests(PostgresFixture pg)
{
    private static string Events(string vehicle, Guid eventId, string type, string data) => $$"""
        {"v":1,"vehicleId":"{{vehicle}}","events":[
          {"eventId":"{{eventId}}","seq":7,"type":"{{type}}","occurredAt":1766299991000,"data":{{data}}}]}
        """;

    private static async Task<long> CountAsync(FleetApiFactory factory, string vehicle)
    {
        var ds = factory.Services.GetRequiredService<NpgsqlDataSource>();
        await using var cmd = ds.CreateCommand("SELECT count(*) FROM telemetry.dropped_ranges WHERE vehicle_id = $1");
        cmd.Parameters.AddWithValue(vehicle);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task DataDropped_olayi_bir_kez_saklanir_diger_olay_tipleri_yok_sayilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-dropped";
        var id = Guid.NewGuid();
        var json = Events(vehicle, id, "DataDropped", """{"fromSeq":1,"toSeq":1000,"count":1000,"reason":"outbox_cap"}""");

        await factory.DeliverMqttAsync(vehicle, "events", json);
        await factory.DeliverMqttAsync(vehicle, "events", json); // broker yeniden teslim etti
        await factory.DeliverMqttAsync(vehicle, "events",
            Events(vehicle, Guid.NewGuid(), "AlarmRaised", """{"ruleId":"low-battery"}"""));

        (await CountAsync(factory, vehicle)).ShouldBe(1);
    }

    [Fact]
    public async Task Konu_araci_ile_govde_araci_farkliysa_reddedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        var json = Events("baska-arac", Guid.NewGuid(), "DataDropped", """{"fromSeq":1,"toSeq":2,"count":2}""");

        await Should.ThrowAsync<InvalidDataException>(() => factory.DeliverMqttAsync("it-dropped-2", "events", json));
        (await CountAsync(factory, "it-dropped-2")).ShouldBe(0);
    }
}
