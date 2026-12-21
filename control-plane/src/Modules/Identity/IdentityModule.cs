using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Identity;

/// <summary>
/// Identity modülü (şema `identity`): Kullanıcılar, giriş, JWT, roller, denetim kaydı.
/// </summary>
public sealed class IdentityModule : IModule
{
    public string Name => "identity";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(IdentityModule).Assembly, ct);
}
