using FleetControl.Modules.Fleet.Application;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary><c>fleet/+/cmd-ack</c> → <see cref="CommandAckService"/>.</summary>
internal sealed class CommandAckMqttHandler(IServiceScopeFactory scopes) : IMqttInboundHandler
{
    public string TopicSuffix => MqttTopics.CommandAck;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var ack = MqttJson.Deserialize<CommandAckMessage>(payload) ?? throw new InvalidDataException("Boş cmd-ack mesajı");
        if (ack.V != CommandAckMessage.SchemaVersion)
            throw new InvalidDataException($"Desteklenmeyen cmd-ack şema sürümü: {ack.V}");
        if (!string.Equals(ack.VehicleId, vehicleId, StringComparison.Ordinal))
            throw new InvalidDataException($"Konu aracı ({vehicleId}) ile gövde aracı ({ack.VehicleId}) farklı");

        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CommandAckService>().HandleAsync(vehicleId, ack, ct);
    }
}
