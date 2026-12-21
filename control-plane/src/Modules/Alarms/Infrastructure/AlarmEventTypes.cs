using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.EventStore;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>Alarm olaylarının kayıttaki adları; araçtaki olay tipleriyle aynı (plan 6.4).</summary>
internal static class AlarmEventTypes
{
    public static readonly EventTypeRegistry Registry = new EventTypeRegistry()
        .Register<AlarmRaised>()
        .Register<AlarmAcknowledged>()
        .Register<AlarmCleared>();

    public static readonly IReadOnlySet<string> FromVehicle =
        new HashSet<string>(StringComparer.Ordinal) { nameof(AlarmRaised), nameof(AlarmCleared) };
}
