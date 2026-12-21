using System.Text.Json;
using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;

namespace FleetControl.Modules.Missions.Application;

/// <summary>Repository deseni: görevi olay kaydından yükler ve yeni olaylarını ekler.</summary>
internal interface IMissionRepository
{
    /// <summary>Görev yoksa (akış boş ya da oluşturma olayı yok) null.</summary>
    Task<Mission?> LoadAsync(Guid missionId, CancellationToken ct);

    /// <summary>Kaydedilmemiş sunucu olaylarını beklenen sürümle ekler (<see cref="ConcurrencyException"/>).</summary>
    Task SaveAsync(Mission mission, EventMetadata metadata, CancellationToken ct);

    /// <summary>Araç olgusunu yinelemeye dayanıklı ekler. Aynı <paramref name="eventId"/> daha önce eklendiyse false.</summary>
    Task<bool> RecordFactAsync(Guid missionId, Guid eventId, IDomainEvent fact, EventMetadata metadata, CancellationToken ct);
}

/// <summary>Okuma modelinden hızlı bakışlar (kullanım senaryolarının ihtiyacı).</summary>
internal interface IMissionReadModel
{
    /// <summary>Görev yoksa <c>Found=false</c>; varsa atanmış araç (atanmamışsa null).</summary>
    Task<(bool Found, string? VehicleId)> FindAssignmentAsync(Guid missionId, CancellationToken ct);
}

/// <summary>Panelin ve REST uçlarının sorguları.</summary>
public interface IMissionQueries
{
    Task<IReadOnlyList<MissionDto>> ListAsync(string? vehicleId, string? state, int limit, CancellationToken ct);
    Task<MissionDetailDto?> GetAsync(Guid missionId, CancellationToken ct);
    Task<MissionReplayDto?> ReplayAsync(Guid missionId, CancellationToken ct);
}

public sealed record WaypointDto(double X, double Y, double Depth, double Speed)
{
    internal Waypoint ToDomain() => new(X, Y, Depth, Speed);
    internal static WaypointDto From(Waypoint w) => new(w.X, w.Y, w.Depth, w.Speed);
}

public sealed record MissionDto(
    Guid MissionId,
    string Name,
    string? VehicleId,
    string State,
    IReadOnlyList<WaypointDto> Waypoints,
    int CurrentWaypoint,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int Version,
    DateTimeOffset UpdatedAt);

/// <param name="Applied">Olay durum makinesine uydu mu; false ise kayıtta ama durumu değiştirmedi.</param>
public sealed record MissionEventDto(
    long GlobalSeq,
    int Version,
    string Type,
    string Source,
    string? VehicleId,
    string? UserId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    JsonElement Data,
    bool Applied);

public sealed record MissionDetailDto(MissionDto Mission, IReadOnlyList<MissionEventDto> Events);

public sealed record MissionReplayDto(
    MissionDto Mission, IReadOnlyList<MissionEventDto> Events, IReadOnlyList<TelemetryPoint> Samples);

internal static class MissionStatusNames
{
    public static string ToWire(this MissionStatus s) => s.ToString().ToLowerInvariant();

    public static bool TryParse(string value, out MissionStatus status) =>
        Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status);
}
