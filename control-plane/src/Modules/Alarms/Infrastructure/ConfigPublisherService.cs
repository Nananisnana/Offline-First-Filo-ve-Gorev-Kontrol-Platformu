using System.Threading.Channels;
using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Alarms.Application;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>
/// Kural kümesini her aracın <c>fleet/{id}/config</c> konusuna retained olarak yayınlar (FR-09).
/// Tetikleyiciler: açılış (broker yeniden kurulmuş olabilir), kural değişikliği (bütün araçlar), yeni araç kaydı
/// (yalnız o araç). İstekler kuyruğa girer; HTTP isteği broker'ı beklemez. Yayın başarısızsa (broker yok) bekleyen
/// istekler korunur ve <see cref="RetryDelay"/> sonra yeniden denenir. Mesaj retained olduğu için çevrimdışı araç
/// da bağlandığında son kural kümesini alır.
/// </summary>
internal sealed class ConfigPublisherService(
    IServiceScopeFactory scopes, IMqttPublisher mqtt, ILogger<ConfigPublisherService> logger)
    : BackgroundService, IConfigPublishQueue
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly Channel<string?> _requests = Channel.CreateUnbounded<string?>();
    private readonly HashSet<string> _pendingVehicles = new(StringComparer.Ordinal);
    private bool _pendingAll = true; // açılışta bir kez herkese

    /// <summary>Başarılı yayın turu sayısı (testler için).</summary>
    public int Rounds { get; private set; }

    public void RequestAll() => _requests.Writer.TryWrite(null);

    public void Request(string vehicleId) => _requests.Writer.TryWrite(vehicleId);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_pendingAll && _pendingVehicles.Count == 0)
                await _requests.Reader.WaitToReadAsync(stoppingToken);
            while (_requests.Reader.TryRead(out var request))
            {
                if (request is null) _pendingAll = true;
                else _pendingVehicles.Add(request);
            }

            try
            {
                await PublishPendingAsync(stoppingToken);
                Rounds++;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Kural kümesi yayınlanamadı, {Delay} sn sonra yeniden denenecek: {Error}",
                    RetryDelay.TotalSeconds, ex.Message);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    private async Task PublishPendingAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var rules = scope.ServiceProvider.GetRequiredService<IRuleRepository>();
        var message = ConfigMessage.From(await rules.GetConfigVersionAsync(ct), await rules.ListAsync(ct));
        var payload = MqttJson.Serialize(message);

        var targets = _pendingAll
            ? (await scope.ServiceProvider.GetRequiredService<IVehicleDirectory>().ListAsync(ct)).Select(v => v.VehicleId)
                .Concat(_pendingVehicles).Distinct(StringComparer.Ordinal).ToList()
            : _pendingVehicles.ToList();

        foreach (var vehicleId in targets)
        {
            await mqtt.PublishAsync(MqttTopics.For(vehicleId, MqttTopics.Config), payload, retain: true, ct);
            _pendingVehicles.Remove(vehicleId);
        }

        _pendingAll = false;
        if (targets.Count > 0)
        {
            logger.LogInformation("Kural kümesi yayınlandı: sürüm {ConfigVersion}, {Rules} kural → {Vehicles}",
                message.ConfigVersion, message.Rules.Count, string.Join(", ", targets));
        }
    }
}

/// <summary>Bulut modunda araçlarla konuşulmaz: yayın istekleri yok sayılır.</summary>
internal sealed class NoConfigPublishing : IConfigPublishQueue
{
    public void RequestAll() { }

    public void Request(string vehicleId) { }
}
