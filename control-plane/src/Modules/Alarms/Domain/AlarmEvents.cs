using FleetControl.SharedKernel.Domain;

namespace FleetControl.Modules.Alarms.Domain;

// Alarm akışının olayları (alarms.events). Kayıttaki adları araçtaki olay tipleriyle aynıdır.
// Contracts'taki aynı adlı kayıtlar modüller arası bildirimdir; bunlar modülün içinde kalan olgulardır.

/// <summary>Araç: kural koşulu araçta gerçekleşti. <c>OccurredAt</c> araçtaki an (FR-11).</summary>
internal sealed record AlarmRaised(
    string VehicleId,
    string RuleId,
    string Severity,
    string Metric,
    string Op,
    double Value,
    double Threshold,
    IReadOnlyList<string> Actions) : DomainEvent;

/// <summary>Sunucu: operatör alarmı gördüğünü onayladı (FR-11, UC-11).</summary>
internal sealed record AlarmAcknowledged(string By) : DomainEvent;

/// <summary>Araç: koşul düştü (<c>condition_cleared</c>) ya da kural kaldırıldı (<c>rule_removed</c>).</summary>
internal sealed record AlarmCleared(string Reason, double? Value) : DomainEvent;
