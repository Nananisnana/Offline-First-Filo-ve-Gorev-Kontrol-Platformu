using FleetControl.Modules.Fleet.Application;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary><c>fleet/+/state</c> → <see cref="VehicleStateService"/>. Her mesaj kendi DI kapsamında işlenir.</summary>
internal sealed class StateMqttHandler(IServiceScopeFactory scopes) : IMqttInboundHandler
{
    public const int SupportedVersion = 1;

    public string TopicSuffix => MqttTopics.State;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var message = MqttJson.Deserialize<StateMessage>(payload) ?? throw new InvalidDataException("Boş state mesajı");
        if (message.V != SupportedVersion)
            throw new InvalidDataException($"Desteklenmeyen state şema sürümü: {message.V}");

        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<VehicleStateService>();
        await service.HandleAsync(vehicleId, message.ToReport(), ct);
    }
}
