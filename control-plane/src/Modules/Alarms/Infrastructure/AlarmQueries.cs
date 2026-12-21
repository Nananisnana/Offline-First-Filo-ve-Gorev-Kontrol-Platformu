using FleetControl.Modules.Alarms.Application;
using FleetControl.SharedKernel.EventStore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>Okuma uçları: liste ve satır okuma modelinden, zaman çizelgesi olay kaydından.</summary>
internal sealed class AlarmQueries(AlarmsDbContext db, [FromKeyedServices(AlarmsModule.Schema)] IEventStore store)
    : IAlarmQueries, IAlarmReadModel
{
    public async Task<IReadOnlyList<AlarmDto>> ListAsync(string? state, string? vehicleId, int limit, CancellationToken ct)
    {
        var query = db.Alarms.AsNoTracking();
        if (state == "open") query = query.Where(a => a.State != "cleared");
        else if (!string.IsNullOrWhiteSpace(state)) query = query.Where(a => a.State == state);
        if (!string.IsNullOrWhiteSpace(vehicleId)) query = query.Where(a => a.VehicleId == vehicleId);
        var rows = await query.OrderByDescending(a => a.RaisedAt).Take(limit).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<AlarmDetailDto?> GetAsync(Guid alarmId, CancellationToken ct)
    {
        var alarm = await ((IAlarmReadModel)this).GetAsync(alarmId, ct);
        if (alarm is null) return null;
        var events = (await store.ReadStreamAsync(alarmId, ct))
            .Select(e => new AlarmEventDto(e.GlobalSeq, e.Version, e.EventType, e.Metadata.Source, e.OccurredAt,
                e.RecordedAt, e.Metadata.UserId))
            .ToList();
        return new AlarmDetailDto(alarm, events);
    }

    public Task<string?> FindVehicleAsync(Guid alarmId, CancellationToken ct) =>
        db.Alarms.AsNoTracking().Where(a => a.AlarmId == alarmId).Select(a => a.VehicleId).FirstOrDefaultAsync(ct);

    async Task<AlarmDto?> IAlarmReadModel.GetAsync(Guid alarmId, CancellationToken ct) =>
        await db.Alarms.AsNoTracking().FirstOrDefaultAsync(a => a.AlarmId == alarmId, ct) is { } row ? ToDto(row) : null;

    private static AlarmDto ToDto(AlarmRow r) => new(
        r.AlarmId, r.VehicleId, r.RuleId, r.Severity, r.Metric, r.Op, r.Value, r.Threshold, r.Actions, r.State,
        r.RaisedAt, r.ReceivedAt, r.AcknowledgedBy, r.AcknowledgedAt, r.ClearedAt, r.ClearReason);
}
