using Microsoft.Extensions.Configuration;

namespace FleetControl.Modules.Sync.Application;

/// <summary>
/// Saha örneğinin senkron ayarları (<c>Sync__*</c> ortam değişkenleri). <see cref="CloudUrl"/> boşsa senkron kapalıdır:
/// saha tek başına tam çalışır, bulut yalnız bir kopyadır (ADR-07).
/// </summary>
public sealed record SyncOptions(
    string? CloudUrl, string? ApiKey, TimeSpan Interval, double SettleSeconds, int MaxBatch, TimeSpan RequestTimeout)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(CloudUrl);

    public static SyncOptions From(IConfiguration configuration) => new(
        CloudUrl: configuration["Sync:CloudUrl"]?.Trim(),
        ApiKey: configuration["Sync:ApiKey"],
        Interval: TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Sync:IntervalSeconds", 15.0))),
        SettleSeconds: Math.Max(0, configuration.GetValue("Sync:SettleSeconds", 3.0)),
        MaxBatch: Math.Clamp(configuration.GetValue("Sync:MaxBatch", 1000), 1, SyncLimits.MaxItemsPerBatch),
        RequestTimeout: TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Sync:TimeoutSeconds", 10.0))));
}

public static class SyncLimits
{
    /// <summary>Bulutun bir istekte kabul ettiği en çok kayıt.</summary>
    public const int MaxItemsPerBatch = 5000;

    /// <summary>Bir turda bir akıştan gönderilen en çok toplu: tek bir akış (ör. biriken telemetri) diğerlerini bekletmesin.</summary>
    public const int MaxBatchesPerStreamPerRun = 50;

    /// <summary>Hata sonrası bekleme üst sınırı.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
}
