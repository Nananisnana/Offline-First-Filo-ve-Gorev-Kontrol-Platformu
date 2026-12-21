using FleetControl.Contracts.Telemetry;
using FleetControl.SharedKernel.Events;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// Observer: Telemetry modülünün <see cref="TelemetryStored"/> olayını dinleyip aracın son görülme
/// zamanını günceller. Telemetry, Fleet'i tanımaz; yalnız olayı yayınlar.
/// </summary>
internal sealed class TelemetryStoredHandler(IVehicleRepository vehicles) : IEventHandler<TelemetryStored>
{
    public Task HandleAsync(TelemetryStored e, CancellationToken ct) =>
        vehicles.TouchLastSeenAsync(e.VehicleId, e.LastSampleAt, ct);
}
