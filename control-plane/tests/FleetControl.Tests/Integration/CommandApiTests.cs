using System.Net;
using System.Text.Json;
using FleetControl.Modules.Fleet.Application;
using Microsoft.Extensions.DependencyInjection;
using static FleetControl.Tests.Integration.IntegrationHelpers;

namespace FleetControl.Tests.Integration;

/// <summary>Komut akışı (ADR-10): kayıt → yayın → onay; süre dolumu; yeniden yayın.</summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class CommandApiTests(PostgresFixture pg)
{
    private static async Task<Guid> SendAsync(HttpClient client, string vehicle, string type = "vehicle.surface", int ttl = 30)
    {
        using var response = await client.PostJsonAsync($"/api/vehicles/{vehicle}/commands", new { type, ttlSeconds = ttl });
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return (await response.JsonAsync()).GetProperty("cmdId").GetGuid();
    }

    private static async Task<JsonElement> CommandAsync(HttpClient client, string vehicle, Guid cmdId) =>
        (await client.GetJsonAsync($"/api/vehicles/{vehicle}/commands")).EnumerateArray()
        .Single(c => c.GetProperty("cmdId").GetGuid() == cmdId);

    private static string Status(JsonElement command) => command.GetProperty("status").GetString()!;

    private static string Ack(string vehicle, Guid cmdId, string status, string? detail = null) => JsonSerializer.Serialize(new
    {
        v = 1, cmdId, vehicleId = vehicle, status, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), detail,
    });

    private static async Task<int> RunAsync(FleetApiFactory factory, Func<CommandMaintenance, Task<int>> step)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await step(scope.ServiceProvider.GetRequiredService<CommandMaintenance>());
    }

    [Fact]
    public async Task Komut_kaydedilir_yayinlanir_ve_onaylar_ileri_gider()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-c-flow";
        await factory.RegisterVehicleAsync(vehicle);

        var cmdId = await SendAsync(client, vehicle);

        var published = factory.Mqtt.Published.Single(p => p.Topic == $"fleet/{vehicle}/cmd");
        published.Retain.ShouldBeFalse();
        var envelope = JsonDocument.Parse(published.Payload).RootElement;
        envelope.GetProperty("cmdId").GetGuid().ShouldBe(cmdId);
        envelope.GetProperty("type").GetString().ShouldBe("vehicle.surface");
        envelope.GetProperty("issuedBy").GetString().ShouldBe("operator@fleet.local"); // jetondaki kullanıcı
        (envelope.GetProperty("expiresAt").GetInt64() - envelope.GetProperty("issuedAt").GetInt64()).ShouldBe(30_000);
        Status(await CommandAsync(client, vehicle, cmdId)).ShouldBe("sent");

        await factory.DeliverMqttAsync(vehicle, "cmd-ack", Ack(vehicle, cmdId, "accepted"));
        Status(await CommandAsync(client, vehicle, cmdId)).ShouldBe("accepted");
        await factory.DeliverMqttAsync(vehicle, "cmd-ack", Ack(vehicle, cmdId, "executed"));
        await factory.DeliverMqttAsync(vehicle, "cmd-ack", Ack(vehicle, cmdId, "accepted"));   // geç gelen kopya
        await factory.DeliverMqttAsync(vehicle, "cmd-ack", Ack(vehicle, cmdId, "duplicate", "executed"));
        Status(await CommandAsync(client, vehicle, cmdId)).ShouldBe("executed");

        (await ScalarAsync(pg.ConnectionString,
            "SELECT count(*) FROM identity.audit_entries WHERE action = 'command.send' AND target = $1",
            $"vehicle:{vehicle}")).ShouldBe(1);
    }

    [Fact]
    public async Task Gorev_komutu_bilinmeyen_tip_ve_gecersiz_sure_reddedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-c-invalid";
        await factory.RegisterVehicleAsync(vehicle);

        foreach (var body in new object[]
                 {
                     new { type = "mission.start", ttlSeconds = 30 },
                     new { type = "self.destruct", ttlSeconds = 30 },
                     new { type = "vehicle.stop", ttlSeconds = 0 },
                     new { type = "vehicle.stop", ttlSeconds = 7200 },
                 })
        {
            using var r = await client.PostJsonAsync($"/api/vehicles/{vehicle}/commands", body);
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        (await client.PostJsonAsync("/api/vehicles/yok/commands", new { type = "agent.ping" }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetJsonAsync($"/api/vehicles/{vehicle}/commands")).GetArrayLength().ShouldBe(0);
        factory.Mqtt.Published.ShouldNotContain(p => p.Topic == $"fleet/{vehicle}/cmd");
    }

    [Fact]
    public async Task Broker_yokken_pending_kalir_broker_donunce_yeniden_yayinlanir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-c-retry";
        await factory.RegisterVehicleAsync(vehicle);

        factory.Mqtt.Offline = true;
        var cmdId = await SendAsync(client, vehicle, "agent.ping");
        Status(await CommandAsync(client, vehicle, cmdId)).ShouldBe("pending");

        factory.Mqtt.Offline = false;
        await Task.Delay(CommandMaintenance.RetryGrace + TimeSpan.FromMilliseconds(300));
        await RunAsync(factory, m => m.RepublishUnsentAsync(CancellationToken.None));

        Status(await CommandAsync(client, vehicle, cmdId)).ShouldBe("sent");
        factory.Mqtt.Published.ShouldContain(p => p.Topic == $"fleet/{vehicle}/cmd" && p.Payload.Contains(cmdId.ToString()));
    }

    [Fact]
    public async Task Suresi_dolan_komut_expired_olur_gec_gelen_arac_onayi_duzeltir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-c-expiry";
        await factory.RegisterVehicleAsync(vehicle);

        var silent = await SendAsync(client, vehicle, "vehicle.stop", ttl: 1);
        var late = await SendAsync(client, vehicle, "vehicle.stop", ttl: 1);
        await Task.Delay(1_200);
        await RunAsync(factory, m => m.ExpireDueAsync(CancellationToken.None)); // arka plan servisi de 5 sn'de bir yapar

        var expired = await EventuallyAsync(() => CommandAsync(client, vehicle, silent), c => Status(c) == "expired",
            TimeSpan.FromSeconds(6));
        Status(expired).ShouldBe("expired");
        expired.GetProperty("ackDetail").GetString().ShouldBe("no_ack_before_expiry");

        // Araç komutu süre içinde almış, onayı geç geldi: aracın söylediği esas
        await factory.DeliverMqttAsync(vehicle, "cmd-ack", Ack(vehicle, late, "executed"));
        Status(await CommandAsync(client, vehicle, late)).ShouldBe("executed");
    }

    [Fact]
    public async Task Baska_aracin_onayi_yok_sayilir_govde_konu_uyusmazligi_reddedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        await factory.RegisterVehicleAsync("it-c-owner");
        await factory.RegisterVehicleAsync("it-c-other");
        var cmdId = await SendAsync(client, "it-c-owner");

        await factory.DeliverMqttAsync("it-c-other", "cmd-ack", Ack("it-c-other", cmdId, "executed"));
        await Should.ThrowAsync<InvalidDataException>(() =>
            factory.DeliverMqttAsync("it-c-other", "cmd-ack", Ack("it-c-owner", cmdId, "executed")));

        Status(await CommandAsync(client, "it-c-owner", cmdId)).ShouldBe("sent");
    }
}
