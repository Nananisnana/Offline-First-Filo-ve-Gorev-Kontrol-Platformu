using FleetControl.Modules.Missions.Application;
using FleetControl.Modules.Missions.Infrastructure;
using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.EventStore;
using FleetControl.SharedKernel.Messaging;
using FleetControl.SharedKernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FleetControl.Modules.Missions;

/// <summary>
/// Missions modülü (şema `missions`): Olay kayıtlı görev (State deseni), araçtan gelen görev olayları, okuma modeli, tekrar oynatma.
/// </summary>
public sealed class MissionsModule : IModule
{
    public const string Schema = "missions";

    public string Name => Schema;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<MissionsDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));

        // Modülün kendi olay kaydı; okuma modeli aynı işlemde projeksiyonla güncellenir.
        // Anahtarlı kayıt: Alarms modülü (Faz 4) kendi şemasında ayrı bir kayıt tutar.
        services.AddKeyedSingleton<IEventStore>(Schema, (sp, _) => new PostgresEventStore(
            sp.GetRequiredService<NpgsqlDataSource>(), Schema, MissionEventTypes.Registry,
            new MissionProjector(MissionEventTypes.Registry, sp.GetRequiredService<ILogger<MissionProjector>>())));

        services.AddScoped<IMissionRepository, EventSourcedMissionRepository>();
        services.AddScoped<IMissionReadModel, MissionReadModel>();
        services.AddScoped<IMissionQueries, MissionQueries>();
        services.AddScoped<IMissionService, MissionService>();
        services.AddScoped<MissionFactService>();
        services.AddSingleton<IMqttInboundHandler, MissionEventsMqttHandler>();

        // Senkron akışı (ADR-07): sahada kaynak, bulutta alıcı. Sync modülü yalnız sözleşmeyi bilir.
        services.AddSingleton<MissionEventsSyncStream>();
        services.AddSingleton<ISyncSource>(sp => sp.GetRequiredService<MissionEventsSyncStream>());
        services.AddSingleton<ISyncSink>(sp => sp.GetRequiredService<MissionEventsSyncStream>());
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(MissionsModule).Assembly, ct);
}
