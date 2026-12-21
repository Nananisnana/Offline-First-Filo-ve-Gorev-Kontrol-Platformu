using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

internal interface ICommandRepository
{
    void Add(VehicleCommand command);
    Task<VehicleCommand?> FindAsync(Guid cmdId, CancellationToken ct);
    Task<IReadOnlyList<VehicleCommand>> ListForVehicleAsync(string vehicleId, int limit, CancellationToken ct);

    /// <summary>Açık (pending|sent) ve süresi <paramref name="now"/> itibarıyla geçmiş komutlar.</summary>
    Task<IReadOnlyList<VehicleCommand>> ListDueAsync(DateTimeOffset now, int max, CancellationToken ct);

    /// <summary>Yayınlanamamış (pending), süresi geçmemiş ve <paramref name="olderThan"/>'dan önce verilmiş komutlar.</summary>
    Task<IReadOnlyList<VehicleCommand>> ListUnsentAsync(DateTimeOffset now, DateTimeOffset olderThan, int max, CancellationToken ct);

    Task SaveChangesAsync(CancellationToken ct);
}
