namespace FleetControl.SharedKernel.Live;

/// <summary>
/// Panele canlı itme ihtiyacı. Gerçeklemesi Host'taki <c>SignalRLivePush</c>
/// (Adapter: <c>IHubContext</c> → bu arayüz). Modüller SignalR'ı bilmez.
/// </summary>
public interface ILivePush
{
    /// <summary>Filo grubundaki bütün istemcilere.</summary>
    Task ToFleetAsync(string name, object payload, CancellationToken ct = default);

    /// <summary>Yalnız belirli bir aracı izleyen istemcilere (<c>vehicle:{id}</c> grubu).</summary>
    Task ToVehicleAsync(string vehicleId, string name, object payload, CancellationToken ct = default);
}
