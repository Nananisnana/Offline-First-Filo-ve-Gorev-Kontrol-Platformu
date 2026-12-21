using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Telemetry;

/// <summary>Telemetri pencere sorguları (Facade). Tekrar oynatma bunu kullanır.</summary>
public interface ITelemetryQueries
{
    /// <param name="bucket">Boşsa ham örnekler; doluysa bu genişlikte kovalara ortalanır.</param>
    Task<IReadOnlyList<TelemetryPoint>> WindowAsync(
        string vehicleId, DateTimeOffset from, DateTimeOffset to, TimeSpan? bucket, CancellationToken ct);
}

public sealed record TelemetryPoint(
    DateTimeOffset Time,
    long Seq,
    double? BatteryPct,
    double? DepthM,
    double? HeadingDeg,
    double? SpeedMps,
    double? PosX,
    double? PosY,
    double? TempC);

/// <summary>Araç başına, bir yazma turunda bir kez yayınlanır.</summary>
public sealed record TelemetryStored(string VehicleId, int Count, long LastSeq, DateTimeOffset LastSampleAt)
    : IIntegrationEvent;
