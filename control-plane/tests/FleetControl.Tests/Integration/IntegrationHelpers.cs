using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace FleetControl.Tests.Integration;

internal static class IntegrationHelpers
{
    public static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public static Task RegisterVehicleAsync(this FleetApiFactory factory, string vehicleId, params string[] capabilities) =>
        factory.DeliverMqttAsync(vehicleId, "state", JsonSerializer.Serialize(new
        {
            v = 1, vehicleId, online = true, agentVersion = "0.3.0", adapter = "sim",
            capabilities = capabilities.Length > 0 ? capabilities : ["telemetry", "mission", "safe_action"],
            lastSeq = 0, pendingOutbox = 0, configVersion = 0,
        }));

    /// <summary>Araçtan gelmiş gibi bir <c>events</c> mesajı.</summary>
    public static string EventsJson(string vehicleId, params (Guid EventId, string Type, long OccurredAt, object Data)[] events) =>
        JsonSerializer.Serialize(new
        {
            v = 1,
            vehicleId,
            events = events.Select((e, i) => new { eventId = e.EventId, seq = i + 1, type = e.Type, occurredAt = e.OccurredAt, data = e.Data }),
        });

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<JsonElement> GetJsonAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.JsonAsync();
    }

    public static Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string url, object? body = null) =>
        body is null ? client.PostAsync(url, null) : client.PostAsJsonAsync(url, body, Json);

    public static async Task<long> ScalarAsync(string connectionString, string sql, params object[] args)
    {
        await using var ds = NpgsqlDataSource.Create(connectionString);
        await using var cmd = ds.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.AddWithValue(a);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    public static async Task<T> EventuallyAsync<T>(Func<Task<T>> probe, Func<T, bool> done, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        T value;
        while (!done(value = await probe()) && DateTime.UtcNow < deadline)
            await Task.Delay(100);
        return value;
    }
}
