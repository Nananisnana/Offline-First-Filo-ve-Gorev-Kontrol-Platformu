using FleetControl.SharedKernel.Messaging;
using MQTTnet;
using MQTTnet.Protocol;

namespace FleetControl.Host.Mqtt;

/// <summary>
/// Adapter deseni: MQTTnet'in <see cref="IMqttClient"/>'ını uygulamanın beklediği
/// <see cref="IMqttPublisher"/> arayüzüne uyarlar. Modüller MQTTnet tiplerini hiç görmez;
/// kütüphane değişirse yalnız bu sınıf değişir.
/// </summary>
internal sealed class MqttPublisher(IMqttClient client) : IMqttPublisher
{
    public async Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, bool retain, CancellationToken ct = default)
    {
        if (!client.IsConnected)
            throw new MqttNotConnectedException();

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload.ToArray())
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(retain)
            .Build();

        var result = await client.PublishAsync(message, ct);
        if (!result.IsSuccess)
            throw new InvalidOperationException($"MQTT yayını reddedildi: {result.ReasonCode} {result.ReasonString}");
    }
}

/// <summary>MQTT kapalıyken (bulut modu) kayıtlı gerçekleme: her yayın denemesi açık hata verir.</summary>
internal sealed class DisabledMqttPublisher : IMqttPublisher
{
    public Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, bool retain, CancellationToken ct = default) =>
        throw new MqttNotConnectedException("MQTT bu örnekte kapalı (MODE=cloud ya da Mqtt__Enabled=false)");
}

internal sealed class MqttNotConnectedException(string message = "MQTT broker'a bağlı değil")
    : InvalidOperationException(message);
