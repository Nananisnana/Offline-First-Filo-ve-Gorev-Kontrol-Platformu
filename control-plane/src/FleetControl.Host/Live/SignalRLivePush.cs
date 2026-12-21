using FleetControl.SharedKernel.Live;
using Microsoft.AspNetCore.SignalR;

namespace FleetControl.Host.Live;

/// <summary>
/// Adapter: SignalR'ın <see cref="IHubContext{THub}"/> arayüzünü modüllerin beklediği
/// <see cref="ILivePush"/>'a uyarlar. Modüller SignalR tiplerini görmez; SignalR değişirse yalnız bu sınıf değişir.
/// </summary>
internal sealed class SignalRLivePush(IHubContext<FleetHub> hub) : ILivePush
{
    public Task ToFleetAsync(string name, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(FleetHub.FleetGroup).SendAsync(name, payload, ct);

    public Task ToVehicleAsync(string vehicleId, string name, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(FleetHub.VehicleGroup(vehicleId)).SendAsync(name, payload, ct);
}
