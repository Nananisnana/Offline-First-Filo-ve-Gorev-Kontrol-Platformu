using FleetControl.Modules.Fleet.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary>
/// 5 sn'de bir: süresi dolan <c>pending|sent</c> komutları <c>expired</c> yapar ve yayınlanamamış
/// komutları yeniden yayınlar. Hata loglanır, döngü sürer (hiçbir arka plan servisi süreci düşürmez).
/// </summary>
internal sealed class CommandExpiryService(IServiceScopeFactory scopes, ILogger<CommandExpiryService> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var maintenance = scope.ServiceProvider.GetRequiredService<CommandMaintenance>();
                await maintenance.ExpireDueAsync(stoppingToken);
                await maintenance.RepublishUnsentAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Komut bakımı başarısız; {Interval} sonra yeniden", Interval);
            }
        }
    }
}
