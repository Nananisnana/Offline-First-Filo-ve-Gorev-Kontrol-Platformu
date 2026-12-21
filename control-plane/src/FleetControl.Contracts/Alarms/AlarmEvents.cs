using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Alarms;

public sealed record AlarmRaised(
    Guid AlarmId, string VehicleId, string RuleId, string Severity, string Metric,
    double Value, double Threshold, DateTimeOffset RaisedAt)
    : IIntegrationEvent;

public sealed record AlarmCleared(Guid AlarmId, string VehicleId, DateTimeOffset ClearedAt) : IIntegrationEvent;

public sealed record AlarmAcknowledged(Guid AlarmId, string VehicleId, string AcknowledgedBy, DateTimeOffset At)
    : IIntegrationEvent;
