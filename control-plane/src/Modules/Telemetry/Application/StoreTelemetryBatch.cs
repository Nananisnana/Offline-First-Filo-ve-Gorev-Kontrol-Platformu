using FleetControl.Contracts.Telemetry;
using FleetControl.Modules.Telemetry.Domain;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Live;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Telemetry.Application;

/// <summary>Panele itilen canlı örnek: hangi araca ait olduğu + son nokta.</summary>
internal sealed record VehicleTickMessage(string VehicleId, TelemetryPoint Point);

/// <summary>
/// Kullanım senaryosu: bir telemetri turunu sakla, araç başına son örneği panele it,
/// araç başına bir <see cref="TelemetryStored"/> olayı yayınla.
/// </summary>
internal sealed class StoreTelemetryBatch(
    ITelemetryStore store, ILivePush live, IEventBus bus, ILogger<StoreTelemetryBatch> logger)
{
    public const string VehicleTick = "VehicleTick";

    public async Task<int> HandleAsync(IReadOnlyList<TelemetryRow> batch, CancellationToken ct)
    {
        if (batch.Count == 0) return 0;

        var inserted = await store.InsertAsync(batch, ct);

        foreach (var group in batch.GroupBy(r => r.VehicleId))
        {
            var last = group.MaxBy(r => r.Seq)!;
            try
            {
                await live.ToVehicleAsync(group.Key, VehicleTick, new VehicleTickMessage(group.Key, ToPoint(last)), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Panele itme başarısızlığı veriyi etkilemez; veri zaten veritabanında.
                logger.LogWarning(ex, "Canlı itme başarısız: {VehicleId}", group.Key);
            }
            await bus.PublishAsync(new TelemetryStored(group.Key, group.Count(), last.Seq, last.Time), ct);
        }
        return inserted;
    }

    internal static TelemetryPoint ToPoint(TelemetryRow r) =>
        new(r.Time, r.Seq, r.BatteryPct, r.DepthM, r.HeadingDeg, r.SpeedMps, r.PosX, r.PosY, r.TempC);
}
