using FleetControl.Modules.Alarms;
using FleetControl.Modules.Fleet;
using FleetControl.Modules.Identity;
using FleetControl.Modules.Missions;
using FleetControl.Modules.Sync;
using FleetControl.Modules.Telemetry;
using FleetControl.SharedKernel.Modules;

namespace FleetControl.Host.Composition;

/// <summary>Monolitin altı modülü. Bütün modülleri tanıyan tek yer bileşim köküdür (ADR-01).</summary>
internal static class ModuleCatalog
{
    public static IReadOnlyList<IModule> All { get; } =
    [
        new IdentityModule(),
        new FleetModule(),
        new TelemetryModule(),
        new MissionsModule(),
        new AlarmsModule(),
        new SyncModule(),
    ];
}
