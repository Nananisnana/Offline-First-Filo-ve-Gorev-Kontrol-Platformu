using FleetControl.Contracts.Fleet;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Live;

namespace FleetControl.Host.Live;

/// <summary>
/// Observer: olay yolundaki modül olaylarını dinler ve panele iter. Yayınlayan modül paneli tanımaz;
/// yeni bir canlı mesaj eklemek için burada bir işleyici eklemek yeterlidir.
/// (Görev, alarm ve komut olayları kendi fazlarında eklenir.)
/// </summary>
internal sealed class LiveEventForwarder(ILivePush live) : IEventHandler<VehiclePresenceChanged>
{
    public Task HandleAsync(VehiclePresenceChanged e, CancellationToken ct) =>
        live.ToFleetAsync(LiveMessages.VehiclePresenceChanged, e, ct);
}
