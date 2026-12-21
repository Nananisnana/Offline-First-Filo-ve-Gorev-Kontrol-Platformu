using FleetControl.Modules.Sync.Application;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Sync;

/// <summary>
/// Sync modülü (şema `sync`): Saha → bulut tek yönlü veri aktarımı (MODE=field iter, MODE=cloud kabul eder).
/// Faz 4: senkron ucunun API anahtarı denetimi. Aktarımın kendisi Faz 6.
/// </summary>
public sealed class SyncModule : IModule
{
    public string Name => "sync";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<SyncApiKeys>();
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(SyncModule).Assembly, ct);
}
