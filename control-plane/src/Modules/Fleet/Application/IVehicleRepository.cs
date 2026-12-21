using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>Repository deseni: alan sınıfı veritabanını bilmez; birim testte sahte gerçekleme kullanılır.</summary>
internal interface IVehicleRepository
{
    Task<Vehicle?> FindAsync(string vehicleId, CancellationToken ct);
    Task<IReadOnlyList<Vehicle>> ListAsync(CancellationToken ct);
    void Add(Vehicle vehicle);
    Task SaveChangesAsync(CancellationToken ct);

    /// <summary>Son görülme zamanını tek bir SQL ifadesiyle ileri alır (geri almaz).</summary>
    Task TouchLastSeenAsync(string vehicleId, DateTimeOffset at, CancellationToken ct);
}
