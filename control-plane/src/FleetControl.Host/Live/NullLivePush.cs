using FleetControl.SharedKernel.Live;

namespace FleetControl.Host.Live;

/// <summary>Faz 1 yer tutucusu: canlı itme Faz 2'de SignalR ile gelir.</summary>
internal sealed class NullLivePush : ILivePush
{
    public Task ToFleetAsync(string name, object payload, CancellationToken ct = default) => Task.CompletedTask;

    public Task ToVehicleAsync(string vehicleId, string name, object payload, CancellationToken ct = default) =>
        Task.CompletedTask;
}
