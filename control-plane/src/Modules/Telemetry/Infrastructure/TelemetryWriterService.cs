using System.Diagnostics;
using FleetControl.Modules.Telemetry.Application;
using FleetControl.Modules.Telemetry.Domain;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>
/// Kanaldan okur; 250 ms'de ya da 1.000 satırda bir toplu yazar. Veritabanı hatasında aynı turu
/// üstel beklemeyle yeniden dener (veri düşürülmez); bu sırada kanal dolarsa geri basınç başlar.
/// </summary>
internal sealed class TelemetryWriterService(
    ChannelTelemetryBuffer buffer, StoreTelemetryBatch storeBatch, ILogger<TelemetryWriterService> logger)
    : BackgroundService
{
    public const int MaxBatch = 1_000;
    public static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(250);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reader = buffer.Reader;
        var batch = new List<TelemetryRow>(MaxBatch);
        while (await reader.WaitToReadAsync(stoppingToken))
        {
            var started = Stopwatch.GetTimestamp();
            while (batch.Count < MaxBatch)
            {
                if (reader.TryRead(out var row))
                {
                    batch.Add(row);
                    continue;
                }
                var remaining = MaxWait - Stopwatch.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero) break;
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wait.CancelAfter(remaining);
                try
                {
                    if (!await reader.WaitToReadAsync(wait.Token)) break;
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    break; // tur süresi doldu
                }
            }

            await WriteWithRetryAsync(batch, stoppingToken);
            batch.Clear();
        }
    }

    private async Task WriteWithRetryAsync(List<TelemetryRow> batch, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            try
            {
                var inserted = await storeBatch.HandleAsync(batch, ct);
                if (inserted < batch.Count)
                    logger.LogInformation("Telemetri turu: {Inserted}/{Count} satır eklendi, {Duplicates} tekrar atlandı",
                        inserted, batch.Count, batch.Count - inserted);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Telemetri yazılamadı ({Count} satır); {Delay} sonra yeniden", batch.Count, delay);
                await Task.Delay(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 10));
            }
        }
    }
}
