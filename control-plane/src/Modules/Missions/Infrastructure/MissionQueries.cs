using System.Text.Json;
using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Missions.Application;
using FleetControl.SharedKernel.EventStore;
using FleetControl.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>
/// Okuma uçları: liste ve ayrıntı okuma modelinden, zaman çizelgesi olay kaydından, tekrar oynatma
/// örnekleri Telemetry modülünün Facade'ından (<see cref="ITelemetryQueries"/>) gelir.
/// </summary>
internal sealed class MissionQueries(
    MissionsDbContext db,
    [FromKeyedServices(MissionsModule.Schema)] IEventStore store,
    ITelemetryQueries telemetry,
    IClock clock) : IMissionQueries
{
    /// <summary>Tekrar oynatma penceresinin görev öncesi/sonrası payı.</summary>
    public static readonly TimeSpan ReplayMargin = TimeSpan.FromSeconds(5);

    /// <summary>Bundan uzun görevlerde örnekler kovalara ortalanır (tek yanıtta en çok ~1.500 kare).</summary>
    public static readonly TimeSpan RawReplayLimit = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan MaxReplayWindow = TimeSpan.FromHours(24);

    public async Task<IReadOnlyList<MissionDto>> ListAsync(string? vehicleId, string? state, int limit, CancellationToken ct)
    {
        var query = db.Missions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(vehicleId)) query = query.Where(m => m.VehicleId == vehicleId);
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(m => m.State == state);
        var rows = await query.OrderByDescending(m => m.CreatedAt).Take(limit).ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<MissionDetailDto?> GetAsync(Guid missionId, CancellationToken ct)
    {
        var row = await db.Missions.AsNoTracking().FirstOrDefaultAsync(m => m.MissionId == missionId, ct);
        if (row is null) return null;
        return new MissionDetailDto(ToDto(row), await EventsAsync(missionId, ct));
    }

    public async Task<MissionReplayDto?> ReplayAsync(Guid missionId, CancellationToken ct)
    {
        var detail = await GetAsync(missionId, ct);
        if (detail is null) return null;

        var mission = detail.Mission;
        IReadOnlyList<TelemetryPoint> samples = [];
        if (mission is { VehicleId: { } vehicleId, StartedAt: { } startedAt })
        {
            var from = startedAt - ReplayMargin;
            var to = (mission.FinishedAt ?? clock.UtcNow) + ReplayMargin;
            if (to - from > MaxReplayWindow) to = from + MaxReplayWindow;
            TimeSpan? bucket = to - from > RawReplayLimit ? (to - from) / 1500 : null;
            samples = await telemetry.WindowAsync(vehicleId, from, to, bucket, ct);
        }

        return new MissionReplayDto(mission, detail.Events, samples);
    }

    private async Task<IReadOnlyList<MissionEventDto>> EventsAsync(Guid missionId, CancellationToken ct)
    {
        var stream = await store.ReadStreamAsync(missionId, ct);
        var (_, trace) = MissionProjector.Rebuild(MissionEventTypes.Registry, missionId, stream);
        return trace.Select(t => new MissionEventDto(
            t.Stored.GlobalSeq, t.Stored.Version, t.Stored.EventType, t.Stored.Metadata.Source,
            t.Stored.Metadata.VehicleId, t.Stored.Metadata.UserId, t.Stored.OccurredAt, t.Stored.RecordedAt,
            t.Stored.Payload, t.Applied)).ToList();
    }

    private static MissionDto ToDto(MissionRow r) => new(
        r.MissionId, r.Name, r.VehicleId, r.State,
        JsonSerializer.Deserialize<List<WaypointDto>>(r.Waypoints, EventTypeRegistry.JsonOptions) ?? [],
        r.CurrentWaypoint, r.CreatedBy, r.CreatedAt, r.StartedAt, r.FinishedAt, r.Version, r.UpdatedAt);
}
