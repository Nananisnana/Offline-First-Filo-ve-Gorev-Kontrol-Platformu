using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Missions;

/// <summary>
/// Missions modülü (şema `missions`): Olay kayıtlı görev (State deseni), araçtan gelen görev olayları, okuma modeli, tekrar oynatma.
/// </summary>
public sealed class MissionsModule : IModule
{
    public string Name => "missions";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(MissionsModule).Assembly, ct);
}
