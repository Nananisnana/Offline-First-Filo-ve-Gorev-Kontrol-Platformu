using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.SharedKernel.Modules;

/// <summary>
/// Monolitin içindeki bir iş yeteneği (Fleet, Telemetry, Missions, Alarms, Identity, Sync).
/// Host yalnız bu arayüzü bilir; modülün iç sınıfları <c>internal</c>'dır (mimari test A4).
/// </summary>
public interface IModule
{
    /// <summary>Modül adı; aynı zamanda veritabanı şemasının adı (ör. "fleet").</summary>
    string Name { get; }

    /// <summary>Modülün servislerini DI kapsayıcısına kaydeder.</summary>
    void AddServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>Uygulama açılışında çalışır: şema migration'ları, tohum veri.</summary>
    Task InitializeAsync(IServiceProvider services, CancellationToken ct);
}
