using FleetControl.Modules.Sync.Application;
using FleetControl.Modules.Sync.Infrastructure;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Sync;

/// <summary>
/// Sync modülü (şema `sync`): Saha → bulut tek yönlü veri aktarımı (ADR-07). Saha örneği (MODE=field) modüllerin
/// kaydettiği akışları imleçle okuyup buluta iter; bulut örneği (MODE=cloud) toplu kayıtları yinelemeye dayanıklı
/// biçimde uygular. Modül hangi akışların olduğunu bilmez: <c>ISyncSource</c>/<c>ISyncSink</c> gerçeklemeleri
/// sahibi olan modüllerde durur.
/// </summary>
public sealed class SyncModule : IModule
{
    public string Name => "sync";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var options = SyncOptions.From(configuration);
        services.AddSingleton(options);
        services.AddSingleton<SyncApiKeys>();
        services.AddSingleton<ISyncStateStore, NpgsqlSyncStateStore>();
        services.AddSingleton<SyncStatus>();
        services.AddSingleton<SyncTrigger>();
        services.AddSingleton<SyncWorker>();
        services.AddHttpClient(HttpSyncTransport.ClientName);
        services.AddSingleton<ISyncTransport, HttpSyncTransport>();

        if (InstanceOptions.From(configuration).IsField && options.Enabled)
            services.AddHostedService<SyncWorkerService>();
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(SyncModule).Assembly, ct);
}
