using FleetControl.Modules.Telemetry.Application;
using FleetControl.SharedKernel.Messaging;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary><c>fleet/+/telemetry</c> → satırlar → tampon. Sıcak yol olay yoluna girmez.</summary>
internal sealed class TelemetryMqttHandler(ITelemetryBuffer buffer) : IMqttInboundHandler
{
    public string TopicSuffix => MqttTopics.Telemetry;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var message = MqttJson.Deserialize<TelemetryMessage>(payload)
                      ?? throw new InvalidDataException("Boş telemetri mesajı");
        foreach (var row in TelemetryMessageMapper.ToRows(vehicleId, message))
            await buffer.EnqueueAsync(row, ct);
    }
}
