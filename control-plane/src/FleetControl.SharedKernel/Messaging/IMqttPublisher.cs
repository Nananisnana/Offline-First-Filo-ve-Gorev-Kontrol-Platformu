namespace FleetControl.SharedKernel.Messaging;

/// <summary>
/// Modüllerin MQTT'ye yayın yapma ihtiyacı. Gerçeklemesi Host'taki <c>MqttPublisher</c>
/// (Adapter: MQTTnet'in istemcisini bu arayüze uyarlar). Modüller MQTTnet tiplerini görmez (DIP).
/// </summary>
public interface IMqttPublisher
{
    Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, bool retain, CancellationToken ct = default);
}

/// <summary>
/// <c>fleet/{vehicleId}/{TopicSuffix}</c> konusuna gelen mesajı işleyen modül bileşeni.
/// Host'taki <c>MqttIngestService</c> mesajı konu sonekine göre ilgili işleyicilere dağıtır.
/// </summary>
public interface IMqttInboundHandler
{
    /// <summary>Konu soneki: "telemetry", "events", "state" ya da "cmd-ack".</summary>
    string TopicSuffix { get; }

    Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct);
}
