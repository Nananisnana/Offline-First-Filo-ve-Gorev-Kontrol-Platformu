using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.EventStore;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>Görev olaylarının kayıttaki adları. Araç olay tipleri de aynı adları kullanır (plan 6.3).</summary>
internal static class MissionEventTypes
{
    public static readonly EventTypeRegistry Registry = new EventTypeRegistry()
        .Register<MissionCreated>()
        .Register<MissionAssigned>()
        .Register<MissionAccepted>()
        .Register<MissionStarted>()
        .Register<WaypointReached>()
        .Register<MissionPaused>()
        .Register<MissionResumed>()
        .Register<MissionCompleted>()
        .Register<MissionAborted>()
        .Register<MissionFailed>();

    /// <summary>Araçtan gelebilecek olay tipleri (sunucu olayları <c>MissionCreated</c>/<c>MissionAssigned</c> hariç).</summary>
    public static readonly IReadOnlySet<string> FromVehicle = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(MissionAccepted), nameof(MissionStarted), nameof(WaypointReached), nameof(MissionPaused),
        nameof(MissionResumed), nameof(MissionCompleted), nameof(MissionAborted), nameof(MissionFailed),
    };
}
