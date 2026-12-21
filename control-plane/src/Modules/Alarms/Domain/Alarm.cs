using FleetControl.SharedKernel.Domain;

namespace FleetControl.Modules.Alarms.Domain;

internal enum AlarmStatus
{
    Raised,
    Acknowledged,
    Cleared,
}

internal static class AlarmStatusNames
{
    public static string ToWire(this AlarmStatus status) => status.ToString().ToLowerInvariant();

    public static bool TryParse(string value, out AlarmStatus status) =>
        Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status);
}

/// <summary>
/// Olay kayıtlı alarm (ADR-04): <c>AlarmRaised → AlarmAcknowledged → AlarmCleared</c>; temizleme onaysız da gelebilir.
/// Araçtan gelen olgular (oluştu, temizlendi) durumu değiştirmeden de kayda girer; operatörün onayı
/// yalnız <see cref="AlarmStatus.Raised"/> durumunda geçerlidir, aksi halde 409.
/// </summary>
internal sealed class Alarm : AggregateRoot
{
    public Guid Id { get; }
    public bool Exists { get; private set; }
    public string VehicleId { get; private set; } = string.Empty;
    public string RuleId { get; private set; } = string.Empty;
    public string Severity { get; private set; } = string.Empty;
    public string Metric { get; private set; } = string.Empty;
    public string Op { get; private set; } = string.Empty;
    public double Value { get; private set; }
    public double Threshold { get; private set; }
    public IReadOnlyList<string> Actions { get; private set; } = [];
    public AlarmStatus Status { get; private set; }
    public DateTimeOffset RaisedAt { get; private set; }
    public string? AcknowledgedBy { get; private set; }
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public DateTimeOffset? ClearedAt { get; private set; }
    public string? ClearReason { get; private set; }

    private Alarm(Guid id) => Id = id;

    public static Alarm Rehydrate(Guid id, IEnumerable<IDomainEvent> history)
    {
        var alarm = new Alarm(id);
        alarm.LoadFromHistory(history);
        return alarm;
    }

    public void Acknowledge(string by, DateTimeOffset at)
    {
        if (!Exists) throw new AlarmNotFoundException(Id);
        if (Status != AlarmStatus.Raised) throw new InvalidAlarmTransitionException(Status, "acknowledge");
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        Raise(new AlarmAcknowledged(by) { OccurredAt = at });
    }

    protected override void Apply(IDomainEvent e)
    {
        switch (e)
        {
            case AlarmRaised raised when !Exists:
                Exists = true;
                VehicleId = raised.VehicleId;
                RuleId = raised.RuleId;
                Severity = raised.Severity;
                Metric = raised.Metric;
                Op = raised.Op;
                Value = raised.Value;
                Threshold = raised.Threshold;
                Actions = raised.Actions;
                Status = AlarmStatus.Raised;
                RaisedAt = raised.OccurredAt;
                break;
            case AlarmAcknowledged ack when Exists && Status == AlarmStatus.Raised:
                Status = AlarmStatus.Acknowledged;
                AcknowledgedBy = ack.By;
                AcknowledgedAt = ack.OccurredAt;
                break;
            case AlarmCleared cleared when Exists && Status != AlarmStatus.Cleared:
                Status = AlarmStatus.Cleared;
                ClearedAt = cleared.OccurredAt;
                ClearReason = cleared.Reason;
                break;
        }
    }
}

internal sealed class AlarmNotFoundException(Guid alarmId) : Exception($"Alarm bulunamadı: {alarmId}");

internal sealed class InvalidAlarmTransitionException(AlarmStatus from, string operation)
    : Exception($"Alarm '{from.ToWire()}' durumunda '{operation}' yapılamaz")
{
    public AlarmStatus From { get; } = from;
    public string Operation { get; } = operation;
}
