using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Telemetry;

/// <summary>
/// Telemetry modülü (şema `telemetry`): Telemetriyi tamponlayıp toplu ve yinelemeye dayanıklı yazmak; pencere sorguları.
/// </summary>
public sealed class TelemetryModule : IModule
{
    public string Name => "telemetry";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(TelemetryModule).Assembly, ct);
}
