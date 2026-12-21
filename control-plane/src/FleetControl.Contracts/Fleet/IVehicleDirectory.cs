namespace FleetControl.Contracts.Fleet;

/// <summary>Fleet modülünün araç bilgisini diğer modüllere açan Facade.</summary>
public interface IVehicleDirectory
{
    Task<VehicleInfo?> FindAsync(string vehicleId, CancellationToken ct);
    Task<IReadOnlyList<VehicleInfo>> ListAsync(CancellationToken ct);
}

public sealed record VehicleInfo(
    string VehicleId,
    string Name,
    string Adapter,
    IReadOnlyList<string> Capabilities,
    bool Online,
    DateTimeOffset? LastSeenAt);

/// <summary>Araç yetenek adları (ajandaki arayüzlerden türetilir).</summary>
public static class VehicleCapabilities
{
    public const string Telemetry = "telemetry";
    public const string Mission = "mission";
    public const string SafeAction = "safe_action";
}
