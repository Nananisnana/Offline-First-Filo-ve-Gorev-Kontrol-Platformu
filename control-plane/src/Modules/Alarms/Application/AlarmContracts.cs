using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// Alarm satırı. <see cref="RaisedAt"/> araçta koşulun gerçekleştiği an, <see cref="ReceivedAt"/> sunucuya ulaştığı an;
/// araç çevrimdışıyken oluşan alarmda ikisi arasında kesinti süresi kadar fark vardır (FR-11).
/// </summary>
public sealed record AlarmDto(
    Guid AlarmId,
    string VehicleId,
    string RuleId,
    string Severity,
    string Metric,
    string Op,
    double Value,
    double Threshold,
    IReadOnlyList<string> Actions,
    string State,
    DateTimeOffset RaisedAt,
    DateTimeOffset ReceivedAt,
    string? AcknowledgedBy,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ClearedAt,
    string? ClearReason);

public sealed record AlarmEventDto(long GlobalSeq, int Version, string Type, string Source, DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt, string? UserId);

public sealed record AlarmDetailDto(AlarmDto Alarm, IReadOnlyList<AlarmEventDto> Events);

public interface IAlarmQueries
{
    Task<IReadOnlyList<AlarmDto>> ListAsync(string? state, string? vehicleId, int limit, CancellationToken ct);
    Task<AlarmDetailDto?> GetAsync(Guid alarmId, CancellationToken ct);
}

public interface IAlarmService
{
    Task<AlarmDto> AcknowledgeAsync(Guid alarmId, CancellationToken ct);
}

internal interface IAlarmRepository
{
    Task<Alarm?> LoadAsync(Guid alarmId, CancellationToken ct);
    Task SaveAsync(Alarm alarm, EventMetadata metadata, CancellationToken ct);
    Task<bool> RecordFactAsync(Guid alarmId, Guid eventId, IDomainEvent fact, EventMetadata metadata, CancellationToken ct);
}

internal interface IAlarmReadModel
{
    /// <summary>Alarm biliniyorsa hangi araca ait olduğu.</summary>
    Task<string?> FindVehicleAsync(Guid alarmId, CancellationToken ct);

    Task<AlarmDto?> GetAsync(Guid alarmId, CancellationToken ct);
}
