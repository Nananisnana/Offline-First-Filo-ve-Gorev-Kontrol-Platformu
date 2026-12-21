using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Infrastructure;
using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.EventStore;
using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Messaging;
using FleetControl.SharedKernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FleetControl.Modules.Alarms;

/// <summary>
/// Alarms modülü (şema `alarms`): Kural CRUD, kuralların araçlara iletilmesi (retained <c>config</c>),
/// araçtan gelen alarm olayları (olay kaydı + okuma modeli), alarm onayı.
/// </summary>
public sealed class AlarmsModule : IModule
{
    public const string Schema = "alarms";

    public string Name => Schema;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AlarmsDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));

        // Missions ile aynı olay kaydı gerçeklemesi, kendi şemasında (anahtarlı kayıt).
        services.AddKeyedSingleton<IEventStore>(Schema, (sp, _) => new PostgresEventStore(
            sp.GetRequiredService<NpgsqlDataSource>(), Schema, AlarmEventTypes.Registry,
            new AlarmProjector(sp.GetRequiredService<ILogger<AlarmProjector>>())));

        // Kurallar
        services.AddScoped<IRuleRepository, EfRuleRepository>();
        services.AddScoped<IRuleService, RuleService>();
        if (InstanceOptions.From(configuration).IsCloud)
        {
            services.AddSingleton<IConfigPublishQueue, NoConfigPublishing>();
        }
        else
        {
            services.AddSingleton<ConfigPublisherService>();
            services.AddSingleton<IConfigPublishQueue>(sp => sp.GetRequiredService<ConfigPublisherService>());
            services.AddHostedService(sp => sp.GetRequiredService<ConfigPublisherService>());
        }
        services.AddScoped<IEventHandler<VehicleRegistered>, VehicleRegisteredHandler>();

        // Alarmlar
        services.AddScoped<IAlarmRepository, EventSourcedAlarmRepository>();
        services.AddScoped<AlarmQueries>();
        services.AddScoped<IAlarmQueries>(sp => sp.GetRequiredService<AlarmQueries>());
        services.AddScoped<IAlarmReadModel>(sp => sp.GetRequiredService<AlarmQueries>());
        services.AddScoped<IAlarmService, AlarmService>();
        services.AddScoped<AlarmFactService>();
        services.AddSingleton<IMqttInboundHandler, AlarmEventsMqttHandler>();

        // Senkron akışı (ADR-07): sahada kaynak, bulutta alıcı. Sync modülü yalnız sözleşmeyi bilir.
        services.AddSingleton<AlarmEventsSyncStream>();
        services.AddSingleton<ISyncSource>(sp => sp.GetRequiredService<AlarmEventsSyncStream>());
        services.AddSingleton<ISyncSink>(sp => sp.GetRequiredService<AlarmEventsSyncStream>());
        services.AddSingleton<RulesSyncStream>();
        services.AddSingleton<ISyncSource>(sp => sp.GetRequiredService<RulesSyncStream>());
        services.AddSingleton<ISyncSink>(sp => sp.GetRequiredService<RulesSyncStream>());
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(AlarmsModule).Assembly, ct);
}
