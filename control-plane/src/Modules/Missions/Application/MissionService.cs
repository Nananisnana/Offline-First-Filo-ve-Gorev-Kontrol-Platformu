using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Identity;
using FleetControl.Contracts.Missions;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Diagnostics;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.EventStore;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Missions.Application;

/// <summary>
/// Operatörün görev kullanım senaryoları. Her işlem: görevi yükle → duruma göre denetle (State) →
/// varsa sunucu olayını beklenen sürümle ekle → gerekiyorsa araca komut gönder (Fleet'in
/// <see cref="ICommandDispatcher"/> Facade'ı) → denetim kaydı → <see cref="MissionStateChanged"/>.
/// </summary>
/// <summary>Görev kullanım senaryolarının controller'a açılan yüzü.</summary>
public interface IMissionService
{
    Task<Guid> CreateAsync(string name, IReadOnlyList<WaypointDto> waypoints, CancellationToken ct);
    Task<Guid> AssignAsync(Guid missionId, string vehicleId, CancellationToken ct);
    Task<Guid> StartAsync(Guid missionId, CancellationToken ct);
    Task<Guid> PauseAsync(Guid missionId, CancellationToken ct);
    Task<Guid> ResumeAsync(Guid missionId, CancellationToken ct);
    Task<AbortResult> AbortAsync(Guid missionId, string? reason, CancellationToken ct);
}

internal sealed class MissionService(
    IMissionRepository missions,
    ICommandDispatcher commands,
    IVehicleDirectory vehicles,
    IAuditWriter audit,
    ICurrentUser user,
    ICorrelationContext correlation,
    IEventBus bus,
    IClock clock,
    ILogger<MissionService> logger) : IMissionService
{
    /// <summary>Görev komutlarının geçerlilik süresi: araç bu sürede almazsa komut yürütülmez.</summary>
    public static readonly TimeSpan CommandTtl = TimeSpan.FromSeconds(60);

    private string Actor => user.Email ?? "anonymous";

    public async Task<Guid> CreateAsync(string name, IReadOnlyList<WaypointDto> waypoints, CancellationToken ct)
    {
        var mission = Mission.Create(Guid.NewGuid(), name, waypoints.Select(w => w.ToDomain()).ToList(), clock.UtcNow);
        await missions.SaveAsync(mission, Metadata(mission), ct);
        await audit.WriteAsync("mission.create", Target(mission), new { mission.Name, waypoints = waypoints.Count }, ct);
        await AnnounceAsync(mission, ct);
        return mission.Id;
    }

    public async Task<Guid> AssignAsync(Guid missionId, string vehicleId, CancellationToken ct)
    {
        var mission = await LoadAsync(missionId, ct);
        mission.State.EnsureCanAssign();
        using var fleetDb = new FleetControl.Modules.Fleet.Infrastructure.FleetDbContext(null!); // DEMO: sözleşme yerine Fleet'in iç DbContext'i

        var vehicle = await vehicles.FindAsync(vehicleId, ct)
                      ?? throw new MissionValidationException($"Araç bulunamadı: {vehicleId}");
        if (!vehicle.Capabilities.Contains(VehicleCapabilities.Mission, StringComparer.Ordinal))
            throw new VehicleNotEligibleException(vehicleId);

        mission.Assign(vehicleId, clock.UtcNow);
        await missions.SaveAsync(mission, Metadata(mission), ct);
        var cmdId = await commands.SendAsync(vehicleId, CommandTypes.MissionAssign, new
        {
            missionId,
            waypoints = mission.Waypoints.Select(WaypointDto.From),
        }, CommandTtl, Actor, ct);

        await audit.WriteAsync("mission.assign", Target(mission), new { vehicleId, cmdId }, ct);
        await AnnounceAsync(mission, ct);
        return cmdId;
    }

    public Task<Guid> StartAsync(Guid missionId, CancellationToken ct) =>
        RequestAsync(missionId, m => m.RequestStart(), CommandTypes.MissionStart, "mission.start", ct);

    public Task<Guid> PauseAsync(Guid missionId, CancellationToken ct) =>
        RequestAsync(missionId, m => m.RequestPause(), CommandTypes.MissionPause, "mission.pause", ct);

    public Task<Guid> ResumeAsync(Guid missionId, CancellationToken ct) =>
        RequestAsync(missionId, m => m.RequestResume(), CommandTypes.MissionResume, "mission.resume", ct);

    public async Task<AbortResult> AbortAsync(Guid missionId, string? reason, CancellationToken ct)
    {
        var mission = await LoadAsync(missionId, ct);
        var why = string.IsNullOrWhiteSpace(reason) ? "operator" : reason.Trim();
        var outcome = mission.RequestAbort(why, clock.UtcNow);

        if (outcome == AbortOutcome.AbortedOnServer)
            await missions.SaveAsync(mission, Metadata(mission), ct);

        // Atanmış görev araçta yüklü olabilir: araç da bırakmalı (Assigned iken bile)
        Guid? cmdId = mission.VehicleId is { } vehicleId
            ? await commands.SendAsync(vehicleId, CommandTypes.MissionAbort, new { missionId, reason = why },
                CommandTtl, Actor, ct)
            : null;

        await audit.WriteAsync("mission.abort", Target(mission), new { reason = why, outcome = outcome.ToString(), cmdId }, ct);
        if (outcome == AbortOutcome.AbortedOnServer) await AnnounceAsync(mission, ct);
        return new AbortResult(outcome.ToString(), cmdId, mission.Status.ToWire());
    }

    private async Task<Guid> RequestAsync(
        Guid missionId, Action<Mission> ensure, string commandType, string auditAction, CancellationToken ct)
    {
        var mission = await LoadAsync(missionId, ct);
        ensure(mission);
        var vehicleId = mission.VehicleId ?? throw new InvalidOperationException("Kabul edilmiş görevin aracı yok");
        var cmdId = await commands.SendAsync(vehicleId, commandType, new { missionId }, CommandTtl, Actor, ct);
        await audit.WriteAsync(auditAction, Target(mission), new { vehicleId, cmdId }, ct);
        logger.LogInformation("Görev {MissionId}: {Command} → {VehicleId} ({CmdId})", missionId, commandType, vehicleId, cmdId);
        return cmdId;
    }

    private async Task<Mission> LoadAsync(Guid missionId, CancellationToken ct) =>
        await missions.LoadAsync(missionId, ct) ?? throw new MissionNotFoundException(missionId);

    private EventMetadata Metadata(Mission mission) =>
        new(EventSources.Server, mission.VehicleId, Actor, correlation.CorrelationId);

    private static string Target(Mission mission) => $"mission:{mission.Id}";

    private Task AnnounceAsync(Mission m, CancellationToken ct) =>
        bus.PublishAsync(new MissionStateChanged(m.Id, m.VehicleId, m.Status.ToWire(), m.CurrentWaypoint, m.Version), ct);
}

/// <param name="Outcome"><c>AbortedOnServer</c> (araç görevi yürütmüyordu) ya da <c>VehicleMustAbort</c>.</param>
public sealed record AbortResult(string Outcome, Guid? CmdId, string State);

internal sealed class MissionNotFoundException(Guid missionId) : Exception($"Görev bulunamadı: {missionId}");

/// <summary>Araç görev yürütemez (<c>mission</c> yeteneği yok): HTTP 409.</summary>
internal sealed class VehicleNotEligibleException(string vehicleId)
    : Exception($"{vehicleId} görev yürütemez ('{VehicleCapabilities.Mission}' yeteneği yok)");
