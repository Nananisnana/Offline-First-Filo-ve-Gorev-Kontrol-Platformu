using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Fleet.Infrastructure;

internal sealed class EfVehicleRepository(FleetDbContext db) : IVehicleRepository
{
    public Task<Vehicle?> FindAsync(string vehicleId, CancellationToken ct) =>
        db.Vehicles.FirstOrDefaultAsync(v => v.VehicleId == vehicleId, ct);

    public async Task<IReadOnlyList<Vehicle>> ListAsync(CancellationToken ct) =>
        await db.Vehicles.AsNoTracking().OrderBy(v => v.VehicleId).ToListAsync(ct);

    public void Add(Vehicle vehicle) => db.Vehicles.Add(vehicle);

    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public Task TouchLastSeenAsync(string vehicleId, DateTimeOffset at, CancellationToken ct) =>
        db.Vehicles
            .Where(v => v.VehicleId == vehicleId && (v.LastSeenAt == null || v.LastSeenAt < at))
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.LastSeenAt, at), ct);
}
