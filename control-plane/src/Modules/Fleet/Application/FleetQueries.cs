using FleetControl.Contracts.Fleet;
using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>Panelin araç kartları için ayrıntılı görünüm.</summary>
public sealed record VehicleDto(
    string VehicleId,
    string Name,
    string Adapter,
    IReadOnlyList<string> Capabilities,
    string Status,
    bool Online,
    DateTimeOffset? LastSeenAt,
    long LastSeq,
    int PendingOutbox,
    int ConfigVersionApplied,
    string? AgentVersion);

/// <summary>Controller'ın kullandığı okuma servisi (Application katmanının dışa açık yüzü).</summary>
public interface IFleetQueries
{
    Task<IReadOnlyList<VehicleDto>> ListAsync(CancellationToken ct);
    Task<VehicleDto?> GetAsync(string vehicleId, CancellationToken ct);
}

internal sealed class FleetQueries(IVehicleRepository vehicles) : IFleetQueries, IVehicleDirectory
{
    public async Task<IReadOnlyList<VehicleDto>> ListAsync(CancellationToken ct) =>
        (await vehicles.ListAsync(ct)).Select(ToDto).ToList();

    public async Task<VehicleDto?> GetAsync(string vehicleId, CancellationToken ct) =>
        await vehicles.FindAsync(vehicleId, ct) is { } v ? ToDto(v) : null;

    // --- IVehicleDirectory (Contracts Facade'ı: diğer modüller için) ---

    public async Task<VehicleInfo?> FindAsync(string vehicleId, CancellationToken ct) =>
        await vehicles.FindAsync(vehicleId, ct) is { } v ? ToInfo(v) : null;

    async Task<IReadOnlyList<VehicleInfo>> IVehicleDirectory.ListAsync(CancellationToken ct) =>
        (await vehicles.ListAsync(ct)).Select(ToInfo).ToList();

    private static VehicleDto ToDto(Vehicle v) => new(
        v.VehicleId, v.Name, v.Adapter, v.Capabilities, v.Status.ToString().ToLowerInvariant(), v.IsOnline,
        v.LastSeenAt, v.LastSeq, v.PendingOutbox, v.ConfigVersionApplied, v.AgentVersion);

    private static VehicleInfo ToInfo(Vehicle v) =>
        new(v.VehicleId, v.Name, v.Adapter, v.Capabilities, v.IsOnline, v.LastSeenAt);
}
