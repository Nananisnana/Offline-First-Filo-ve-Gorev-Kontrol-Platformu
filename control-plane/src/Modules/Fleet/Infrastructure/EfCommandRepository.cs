using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Fleet.Infrastructure;

internal sealed class EfCommandRepository(FleetDbContext db) : ICommandRepository
{
    public void Add(VehicleCommand command) => db.Commands.Add(command);

    public Task<VehicleCommand?> FindAsync(Guid cmdId, CancellationToken ct) =>
        db.Commands.FirstOrDefaultAsync(c => c.CmdId == cmdId, ct);

    public async Task<IReadOnlyList<VehicleCommand>> ListForVehicleAsync(string vehicleId, int limit, CancellationToken ct) =>
        await db.Commands.AsNoTracking()
            .Where(c => c.VehicleId == vehicleId)
            .OrderByDescending(c => c.IssuedAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<VehicleCommand>> ListDueAsync(DateTimeOffset now, int max, CancellationToken ct) =>
        await db.Commands
            .Where(c => (c.Status == CommandStatus.Pending || c.Status == CommandStatus.Sent) && c.ExpiresAt < now)
            .OrderBy(c => c.ExpiresAt)
            .Take(max)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<VehicleCommand>> ListUnsentAsync(
        DateTimeOffset now, DateTimeOffset olderThan, int max, CancellationToken ct) =>
        await db.Commands
            .Where(c => c.Status == CommandStatus.Pending && c.ExpiresAt > now && c.IssuedAt < olderThan)
            .OrderBy(c => c.IssuedAt)
            .Take(max)
            .ToListAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
