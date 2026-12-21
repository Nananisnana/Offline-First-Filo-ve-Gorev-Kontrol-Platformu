using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Fleet.Domain;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// Kullanım senaryosu: araçtan gelen durum mesajını işle. Bilinmeyen araç otomatik kaydedilir (FR-02);
/// çevrimiçi/çevrimdışı değişimi olay olarak duyurulur (Observer: dinleyenleri Fleet bilmez).
/// </summary>
internal sealed class VehicleStateService(
    IVehicleRepository vehicles, IEventBus bus, IClock clock, ILogger<VehicleStateService> logger)
{
    public async Task HandleAsync(string vehicleId, VehicleStateReport report, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var vehicle = await vehicles.FindAsync(vehicleId, ct);
        var registered = false;
        if (vehicle is null)
        {
            vehicle = Vehicle.Register(vehicleId, now);
            vehicles.Add(vehicle);
            registered = true;
        }

        var presenceChanged = vehicle.ApplyState(report, now);
        await vehicles.SaveChangesAsync(ct);

        if (registered)
        {
            logger.LogInformation("Araç otomatik kaydedildi: {VehicleId} ({Adapter})", vehicleId, vehicle.Adapter);
            await bus.PublishAsync(new VehicleRegistered(vehicleId, vehicle.Name, vehicle.Adapter, vehicle.Capabilities), ct);
        }
        if (presenceChanged || registered)
        {
            logger.LogInformation("Araç {VehicleId} {Presence} ({Reason})",
                vehicleId, vehicle.IsOnline ? "çevrimiçi" : "çevrimdışı", report.Reason ?? "state");
            await bus.PublishAsync(new VehiclePresenceChanged(vehicleId, vehicle.IsOnline, now, report.Reason), ct);
        }
    }
}
