namespace FleetControl.Modules.Telemetry.Domain;

/// <summary>Bir telemetri örneği. <c>(VehicleId, Seq)</c> araç başına benzersizdir.</summary>
internal sealed record TelemetryRow(
    string VehicleId,
    long Seq,
    DateTimeOffset Time,
    float BatteryPct,
    float DepthM,
    float HeadingDeg,
    float SpeedMps,
    float PosX,
    float PosY,
    float TempC);
