using System.Text.Json;
using FleetControl.Host.Live;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Uçtan uca canlı yol (MQTT hariç): state/telemetri mesajı → modül → olay yolu / ILivePush → SignalR → istemci.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public class LiveHubTests(PostgresFixture pg)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static HubConnection Connect(FleetApiFactory factory, string? role = "viewer") =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, FleetHub.Path.TrimStart('/')), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling; // TestServer WebSocket desteklemez
                if (role is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(factory.TokenFor(role));
            })
            .Build();

    [Fact]
    public async Task Varlik_degisimi_filo_grubundaki_istemciye_gelir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-live-presence";
        await using var hub = Connect(factory);
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>(LiveMessages.VehiclePresenceChanged, e =>
        {
            if (e.GetProperty("vehicleId").GetString() == vehicle) received.TrySetResult(e);
        });
        await hub.StartAsync();

        await factory.DeliverMqttAsync(vehicle, "state", $$"""{"v":1,"vehicleId":"{{vehicle}}","online":true,"adapter":"sim","capabilities":["telemetry"]}""");

        var e = await received.Task.WaitAsync(Wait);
        e.GetProperty("online").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Telemetri_yalniz_araca_abone_istemciye_canli_itilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-live-tick";
        await using var subscriber = Connect(factory);
        await using var bystander = Connect(factory);
        var tick = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bystanderGotTick = false;
        subscriber.On<JsonElement>(LiveMessages.VehicleTick, t => tick.TrySetResult(t));
        bystander.On<JsonElement>(LiveMessages.VehicleTick, _ => bystanderGotTick = true);
        await subscriber.StartAsync();
        await bystander.StartAsync();
        await subscriber.InvokeAsync("SubscribeVehicle", vehicle);

        await factory.DeliverMqttAsync(vehicle, "telemetry", $$$"""
            {"v":1,"vehicleId":"{{{vehicle}}}","sentAt":1766300000123,"samples":[
              {"seq":1,"ts":1766300000000,"m":{"battery_pct":77.2,"depth_m":1.8,"heading_deg":92.1,"speed_mps":0.6,"pos_x":12.3,"pos_y":4.1,"temp_c":41.0}},
              {"seq":2,"ts":1766300001000,"m":{"battery_pct":77.1,"depth_m":1.9,"heading_deg":92.0,"speed_mps":0.6,"pos_x":12.4,"pos_y":4.2,"temp_c":41.1}}]}
            """);

        var t = await tick.Task.WaitAsync(Wait);
        t.GetProperty("vehicleId").GetString().ShouldBe(vehicle);
        t.GetProperty("point").GetProperty("seq").GetInt64().ShouldBe(2); // turun son örneği
        t.GetProperty("point").GetProperty("batteryPct").GetDouble().ShouldBe(77.1, 0.01);
        bystanderGotTick.ShouldBeFalse();
    }

    [Fact]
    public async Task Gecersiz_arac_kimligiyle_abonelik_reddedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        await using var hub = Connect(factory);
        await hub.StartAsync();

        await Should.ThrowAsync<HubException>(() => hub.InvokeAsync("SubscribeVehicle", new string('x', 65)));
    }

    [Fact]
    public async Task Jetonsuz_baglanti_reddedilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        await using var hub = Connect(factory, role: null);

        var ex = await Should.ThrowAsync<HttpRequestException>(() => hub.StartAsync());
        ex.StatusCode.ShouldBe(System.Net.HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Alarm_olayi_butun_panellere_itilir()
    {
        await using var factory = new FleetApiFactory(pg.ConnectionString);
        const string vehicle = "it-live-alarm";
        await factory.RegisterVehicleAsync(vehicle);
        await using var hub = Connect(factory);
        var raised = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>(LiveMessages.AlarmRaised, e =>
        {
            if (e.GetProperty("vehicleId").GetString() == vehicle) raised.TrySetResult(e);
        });
        await hub.StartAsync();

        var alarmId = Guid.NewGuid();
        await factory.DeliverMqttAsync(vehicle, "events", IntegrationHelpers.EventsJson(vehicle,
            (Guid.NewGuid(), "AlarmRaised", 1766300000000, new
            {
                alarmId, ruleId = "low-battery", severity = "warning", metric = "battery_pct", op = "<",
                value = 18.4, threshold = 20, actions = new[] { "surface" },
            })));

        var e = await raised.Task.WaitAsync(Wait);
        e.GetProperty("alarmId").GetGuid().ShouldBe(alarmId);
        e.GetProperty("raisedAt").GetDateTimeOffset().ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1766300000000));
    }
}
