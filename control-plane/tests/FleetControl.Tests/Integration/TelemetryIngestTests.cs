using System.Net.Http.Json;
using System.Text.Json;
using FleetControl.Contracts.Telemetry;
using Npgsql;

namespace FleetControl.Tests.Integration;

[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class TelemetryIngestTests(PostgresFixture pg)
{
    private static string TelemetryJson(string vehicleId, long fromSeq, int count, long baseTs)
    {
        var samples = Enumerable.Range(0, count).Select(i => new
        {
            seq = fromSeq + i,
            ts = baseTs + (fromSeq + i) * 1000,
            m = new { battery_pct = 90.0 - i * 0.01, depth_m = 1.5, heading_deg = 90.0, speed_mps = 0.5, pos_x = 10.0, pos_y = 5.0, temp_c = 35.0 },
        });
        return JsonSerializer.Serialize(new { v = 1, vehicleId, sentAt = baseTs, samples });
    }

    private async Task<long> CountAsync(string vehicleId)
    {
        await using var conn = new NpgsqlConnection(pg.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM telemetry.samples WHERE vehicle_id = @v", conn);
        cmd.Parameters.AddWithValue("v", vehicleId);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<long> WaitForCountAsync(string vehicleId, long expected, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        long count;
        while ((count = await CountAsync(vehicleId)) < expected && DateTime.UtcNow < deadline)
            await Task.Delay(100);
        return count;
    }

    [Fact]
    public async Task Yuz_ornek_yuz_satir_olur_ayni_mesajlar_tekrar_gelince_hala_yuzdur()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        _ = factory.CreateClient(); // sunucuyu ve arka plan servislerini başlat
        const string vehicle = "it-veh-100";
        var baseTs = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds();

        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, 1, 50, baseTs));
        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, 51, 50, baseTs));
        (await WaitForCountAsync(vehicle, 100, TimeSpan.FromSeconds(10))).ShouldBe(100);

        // En az bir kez teslim: aynı mesajlar ikinci kez gelir
        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, 1, 50, baseTs));
        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, 51, 50, baseTs));
        await Task.Delay(1000); // yazıcının en az bir turu
        (await CountAsync(vehicle)).ShouldBe(100);
    }

    [Fact]
    public async Task Pencere_ham_ve_kovali_sorgulanir_son_ornek_doner()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        using var client = factory.CreateClient();
        const string vehicle = "it-veh-window";
        var baseTs = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeMilliseconds();
        await factory.DeliverMqttAsync(vehicle, "telemetry", TelemetryJson(vehicle, 1, 60, baseTs));
        await WaitForCountAsync(vehicle, 60, TimeSpan.FromSeconds(10));

        var raw = await client.GetFromJsonAsync<List<TelemetryPoint>>($"/api/vehicles/{vehicle}/telemetry", JsonSerializerOptions.Web);
        raw!.Count.ShouldBe(60);
        raw.Select(p => p.Seq).ShouldBeInOrder();

        var bucketed = await client.GetFromJsonAsync<List<TelemetryPoint>>($"/api/vehicles/{vehicle}/telemetry?bucket=10", JsonSerializerOptions.Web);
        bucketed!.Count.ShouldBeInRange(6, 7);
        bucketed.Sum(p => 1).ShouldBeLessThan(raw.Count);

        var latest = await client.GetFromJsonAsync<TelemetryPoint>($"/api/vehicles/{vehicle}/telemetry/latest", JsonSerializerOptions.Web);
        latest!.Seq.ShouldBe(60);

        (await client.GetAsync($"/api/vehicles/{vehicle}/telemetry?bucket=-1")).StatusCode.ShouldBe(System.Net.HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/vehicles/yok/telemetry/latest")).StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound);
    }
}
