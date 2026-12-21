using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Alarms;

/// <summary>
/// Alarms modülü (şema `alarms`): Kural CRUD, kuralların araçlara iletilmesi, araçtan gelen alarm olayları, alarm onayı.
/// </summary>
public sealed class AlarmsModule : IModule
{
    public string Name => "alarms";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(AlarmsModule).Assembly, ct);
}
