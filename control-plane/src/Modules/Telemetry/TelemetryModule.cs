using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Telemetry.Application;
using FleetControl.Modules.Telemetry.Infrastructure;
using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Messaging;
using FleetControl.SharedKernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FleetControl.Modules.Telemetry;

/// <summary>
/// Telemetry modülü (şema `telemetry`): Telemetriyi tamponlayıp toplu ve yinelemeye dayanıklı yazmak; pencere sorguları.
/// </summary>
public sealed class TelemetryModule : IModule
{
    public string Name => "telemetry";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<TelemetryDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<ITelemetryQueries, TelemetryQueries>();

        services.AddSingleton<ChannelTelemetryBuffer>();
        services.AddSingleton<ITelemetryBuffer>(sp => sp.GetRequiredService<ChannelTelemetryBuffer>());
        services.AddSingleton<ITelemetryStore, NpgsqlTelemetryStore>();
        services.AddSingleton<StoreTelemetryBatch>();
        services.AddHostedService<TelemetryWriterService>();
        services.AddSingleton<IMqttInboundHandler, TelemetryMqttHandler>();

        services.AddScoped<IDroppedRangeStore, EfDroppedRangeStore>();
        services.AddSingleton<IMqttInboundHandler, DataDroppedMqttHandler>();

        // Senkron akışı (ADR-07): sahada kaynak, bulutta alıcı. Sync modülü yalnız sözleşmeyi bilir.
        services.AddSingleton<TelemetrySyncStream>();
        services.AddSingleton<ISyncSource>(sp => sp.GetRequiredService<TelemetrySyncStream>());
        services.AddSingleton<ISyncSink>(sp => sp.GetRequiredService<TelemetrySyncStream>());
    }

    public Task InitializeAsync(IServiceProvider services, CancellationToken ct) =>
        ModuleMigrations.RunAsync(services, Name, typeof(TelemetryModule).Assembly, ct);
}
