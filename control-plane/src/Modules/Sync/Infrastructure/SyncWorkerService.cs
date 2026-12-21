using FleetControl.Modules.Sync.Application;
using FleetControl.Modules.Sync.Domain;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Sync.Infrastructure;

/// <summary>
/// Saha örneğinde (MODE=field ve <c>Sync:CloudUrl</c> dolu) senkron turlarını çalıştırır: başarıdan sonra
/// <see cref="SyncOptions.Interval"/> kadar, hatadan sonra üstel artan (en çok 30 sn) bekler. Bulut kapalıyken
/// saha işini sürdürür; veriler zaten sahanın veritabanındadır, yalnız imleç ilerlemez (ADR-07).
/// </summary>
internal sealed class SyncWorkerService(
    SyncWorker worker, SyncStatus status, SyncTrigger trigger, SyncOptions options, IClock clock,
    ILogger<SyncWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Senkron başladı: hedef {CloudUrl}, aralık {Interval} sn", options.CloudUrl, options.Interval.TotalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                var result = await worker.RunOnceAsync(stoppingToken);
                status.Succeeded(clock.UtcNow, result.Items);
                delay = options.Interval;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                var failures = status.Failed(clock.UtcNow, ex.Message);
                delay = SyncBackoff.Delay(failures, SyncLimits.MaxBackoff);
                logger.LogWarning("Senkron turu başarısız ({Failures}. kez), {Delay} sn sonra yeniden: {Error}",
                    failures, delay.TotalSeconds, ex.Message);
            }

            status.Scheduled(clock.UtcNow + delay);
            try
            {
                await trigger.WaitAsync(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
