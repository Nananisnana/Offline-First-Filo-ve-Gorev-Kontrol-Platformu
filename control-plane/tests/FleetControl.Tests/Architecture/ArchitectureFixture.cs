using System.Reflection;
using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Alarms;
using FleetControl.Modules.Fleet;
using FleetControl.Modules.Identity;
using FleetControl.Modules.Missions;
using FleetControl.Modules.Sync;
using FleetControl.Modules.Telemetry;
using NetArchTest.Rules;

namespace FleetControl.Tests.Architecture;

internal static class Arch
{
    public static readonly Assembly[] ModuleAssemblies =
    [
        typeof(FleetModule).Assembly,
        typeof(TelemetryModule).Assembly,
        typeof(MissionsModule).Assembly,
        typeof(AlarmsModule).Assembly,
        typeof(IdentityModule).Assembly,
        typeof(SyncModule).Assembly,
    ];

    public static readonly Assembly ContractsAssembly = typeof(IVehicleDirectory).Assembly;

    /// <summary>Modülün kök ad alanı: derleme adıyla aynı (ör. FleetControl.Modules.Fleet).</summary>
    public static string RootNamespace(Assembly assembly) => assembly.GetName().Name!;

    public static TheoryData<string> ModuleNames()
    {
        var data = new TheoryData<string>();
        foreach (var a in ModuleAssemblies) data.Add(RootNamespace(a));
        return data;
    }

    public static Assembly ByName(string name) => ModuleAssemblies.Single(a => RootNamespace(a) == name);

    public static string Explain(TestResult result) =>
        result.IsSuccessful
            ? string.Empty
            : "Kuralı ihlal eden tipler: " + string.Join(", ", result.FailingTypeNames ?? []);
}
