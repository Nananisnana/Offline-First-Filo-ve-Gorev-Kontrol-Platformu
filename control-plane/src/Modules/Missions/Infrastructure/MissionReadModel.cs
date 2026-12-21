using FleetControl.Modules.Missions.Application;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Missions.Infrastructure;

internal sealed class MissionReadModel(MissionsDbContext db) : IMissionReadModel
{
    public async Task<(bool Found, string? VehicleId)> FindAssignmentAsync(Guid missionId, CancellationToken ct)
    {
        var row = await db.Missions.AsNoTracking()
            .Where(m => m.MissionId == missionId)
            .Select(m => new { m.VehicleId })
            .FirstOrDefaultAsync(ct);
        return row is null ? (false, null) : (true, row.VehicleId);
    }
}
