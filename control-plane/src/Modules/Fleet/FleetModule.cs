using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Fleet;

/// <summary>
/// Fleet modülü (şema `fleet`): Araç kaydı (ilk state mesajında otomatik), çevrimiçi/çevrimdışı durumu, komut gönderme, onay ve süre dolumu.
/// </summary>
public sealed class FleetModule : IModule
{
    public string Name => "fleet";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(FleetModule).Assembly, ct);
}
