using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Infrastructure;
using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Messaging;
using FleetControl.SharedKernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FleetControl.Modules.Fleet;

/// <summary>
/// Fleet modülü (şema `fleet`): Araç kaydı (ilk state mesajında otomatik), çevrimiçi/çevrimdışı durumu, komut gönderme, onay ve süre dolumu.
/// </summary>
public sealed class FleetModule : IModule
{
    public string Name => "fleet";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<FleetDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<IVehicleRepository, EfVehicleRepository>();
        services.AddScoped<VehicleStateService>();
        services.AddScoped<FleetQueries>();
        services.AddScoped<IFleetQueries>(sp => sp.GetRequiredService<FleetQueries>());
        services.AddScoped<IVehicleDirectory>(sp => sp.GetRequiredService<FleetQueries>());

        services.AddSingleton<IMqttInboundHandler, StateMqttHandler>();
        services.AddScoped<IEventHandler<TelemetryStored>, TelemetryStoredHandler>();

        // Komutlar (ADR-10): kayıt → yayın → onay → süre dolumu
        services.AddScoped<ICommandRepository, EfCommandRepository>();
        services.AddScoped<CommandPublisher>();
        services.AddScoped<ICommandDispatcher, CommandDispatcher>();
        services.AddScoped<CommandAckService>();
        services.AddScoped<CommandMaintenance>();
        services.AddScoped<ICommandQueries, CommandQueries>();
        services.AddSingleton<IMqttInboundHandler, CommandAckMqttHandler>();
        services.AddHostedService<CommandExpiryService>();

        // Senkron akışı (ADR-07): sahada kaynak, bulutta alıcı. Sync modülü yalnız sözleşmeyi bilir.
        services.AddSingleton<VehiclesSyncStream>();
        services.AddSingleton<ISyncSource>(sp => sp.GetRequiredService<VehiclesSyncStream>());
        services.AddSingleton<ISyncSink>(sp => sp.GetRequiredService<VehiclesSyncStream>());
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(FleetModule).Assembly, ct);
}
