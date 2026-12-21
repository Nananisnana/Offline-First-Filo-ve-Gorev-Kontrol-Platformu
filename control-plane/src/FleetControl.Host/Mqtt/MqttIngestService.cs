using System.Buffers;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace FleetControl.Host.Mqtt;

/// <summary>
/// Broker'a bağlanır, <c>fleet/+/telemetry|events|state|cmd-ack</c> konularına abone olur ve gelen
/// mesajı konu sonekine göre modüllerin <see cref="IMqttInboundHandler"/>'larına dağıtır.
///
/// - Kalıcı oturum (<c>clean_start=false</c> + oturum süresi): kontrol düzlemi kapalıyken gelen
///   QoS 1 mesajlar broker'da bekler.
/// - Kendi yeniden bağlanma döngüsü: 1 → 2 → 4 … → 30 sn.
/// - İşleyici beklerse (ör. telemetri kanalı dolu) PUBACK gecikir: geri basınç broker'a yansır.
/// </summary>
internal sealed class MqttIngestService(
    IMqttClient client,
    IOptions<MqttOptions> options,
    IEnumerable<IMqttInboundHandler> handlers,
    ILogger<MqttIngestService> logger) : BackgroundService
{
    private static readonly string[] Subscriptions =
        [MqttTopics.Telemetry, MqttTopics.Events, MqttTopics.State, MqttTopics.CommandAck];

    private const uint SessionExpirySeconds = 7 * 24 * 3600;
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly ILookup<string, IMqttInboundHandler> _bySuffix = handlers.ToLookup(h => h.TopicSuffix);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        client.ApplicationMessageReceivedAsync += e => DispatchAsync(e, stoppingToken);
        client.DisconnectedAsync += e =>
        {
            if (!stoppingToken.IsCancellationRequested && e.ClientWasConnected)
                logger.LogWarning("MQTT bağlantısı koptu: {Reason}", e.Reason);
            return Task.CompletedTask;
        };

        var backoff = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    var result = await client.ConnectAsync(BuildOptions(), stoppingToken);
                    await SubscribeAsync(stoppingToken);
                    logger.LogInformation("MQTT bağlandı ({Host}:{Port}, oturum mevcut: {SessionPresent})",
                        options.Value.Host, options.Value.Port, result.IsSessionPresent);
                    backoff = TimeSpan.FromSeconds(1);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("MQTT bağlanamadı: {Error}; {Delay} sonra yeniden", ex.Message, backoff);
                    await Task.Delay(backoff, stoppingToken);
                    backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
                    continue;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (client.IsConnected)
        {
            // Normal ayrılma: oturum korunur (session expiry), kapalıyken gelenler kuyrukta bekler.
            await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), cancellationToken);
        }
    }

    private MqttClientOptions BuildOptions()
    {
        var o = options.Value;
        return new MqttClientOptionsBuilder()
            .WithTcpServer(o.Host, o.Port)
            .WithClientId(o.ClientId)
            .WithCredentials(o.Username, o.Password)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithCleanStart(false)
            .WithSessionExpiryInterval(SessionExpirySeconds)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(15))
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();
    }

    private async Task SubscribeAsync(CancellationToken ct)
    {
        var builder = new MqttClientSubscribeOptionsBuilder();
        foreach (var suffix in Subscriptions)
            builder.WithTopicFilter(f => f.WithTopic($"{MqttTopics.Root}/+/{suffix}")
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce));
        await client.SubscribeAsync(builder.Build(), ct);
    }

    private async Task DispatchAsync(MqttApplicationMessageReceivedEventArgs e, CancellationToken ct)
    {
        var topic = e.ApplicationMessage.Topic;
        if (!MqttTopics.TryParse(topic, out var vehicleId, out var suffix))
        {
            logger.LogWarning("Beklenmeyen konu atlandı: {Topic}", topic);
            return;
        }

        var payload = new ReadOnlyMemory<byte>(e.ApplicationMessage.Payload.ToArray());
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["vehicleId"] = vehicleId });
        foreach (var handler in _bySuffix[suffix])
        {
            try
            {
                await handler.HandleAsync(vehicleId, payload, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Bozuk bir mesaj ya da işleyici hatası alımı durdurmaz; mesaj onaylanır ve loglanır.
                logger.LogError(ex, "MQTT mesajı işlenemedi: {Topic} ({Handler})", topic, handler.GetType().Name);
            }
        }
    }
}
