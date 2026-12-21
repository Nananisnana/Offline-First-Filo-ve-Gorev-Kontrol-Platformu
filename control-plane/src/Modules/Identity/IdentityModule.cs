using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Infrastructure;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Identity;

/// <summary>
/// Identity modülü (şema `identity`): Kullanıcılar, giriş, JWT, roller, denetim kaydı.
/// Faz 3'te yalnız denetim kaydı ve isteğin kullanıcısı var; giriş ve roller Faz 4'te.
/// </summary>
public sealed class IdentityModule : IModule
{
    public string Name => "identity";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<IAuditWriter, PostgresAuditWriter>();
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(IdentityModule).Assembly, ct);
}
