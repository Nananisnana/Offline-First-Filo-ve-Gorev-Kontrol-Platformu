using FleetControl.SharedKernel.Modules;

namespace FleetControl.Host.Composition;

/// <summary>
/// Açılışta modülleri sırayla başlatır (migration, tohum veri). Veritabanı henüz hazır değilse
/// üstel beklemeyle yeniden dener; süreç ilk bağlantı hatasında düşmez.
/// </summary>
internal static class ModuleInitializer
{
    public static async Task InitializeAllAsync(
        IServiceProvider services, IEnumerable<IModule> modules, ILogger logger, CancellationToken ct,
        int maxAttempts = 8)
    {
        foreach (var module in modules)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await module.InitializeAsync(services, ct);
                    logger.LogInformation("Modül başlatıldı: {Module}", module.Name);
                    break;
                }
                catch (Exception ex) when (attempt < maxAttempts && !ct.IsCancellationRequested)
                {
                    var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt - 1)));
                    logger.LogWarning(ex, "Modül {Module} başlatılamadı (deneme {Attempt}); {Delay} sonra yeniden",
                        module.Name, attempt, delay);
                    await Task.Delay(delay, ct);
                }
            }
        }
    }
}
