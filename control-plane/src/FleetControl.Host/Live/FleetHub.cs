using FleetControl.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FleetControl.Host.Live;

/// <summary>
/// Panelin canlı bağlantı noktası (<c>/hubs/fleet</c>). Her bağlantı <c>fleet</c> grubuna girer;
/// bir aracı izleyen istemci ayrıca <c>vehicle:{id}</c> grubuna abone olur.
/// Sunucu → istemci mesaj adları <see cref="LiveMessages"/>'ta. Bağlanmak için geçerli JWT gerekir (en az viewer);
/// tarayıcı jetonu <c>access_token</c> sorgu parametresiyle yollar.
/// </summary>
[Authorize(Policy = Policies.Viewer)]
public sealed class FleetHub(ILogger<FleetHub> logger) : Hub
{
    public const string Path = "/hubs/fleet";
    public const string FleetGroup = "fleet";
    private const int MaxVehicleIdLength = 64;

    public static string VehicleGroup(string vehicleId) => $"vehicle:{vehicleId}";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, FleetGroup);
        await base.OnConnectedAsync();
    }

    public Task SubscribeVehicle(string vehicleId)
    {
        Validate(vehicleId);
        logger.LogDebug("Canlı abonelik: {ConnectionId} → {VehicleId}", Context.ConnectionId, vehicleId);
        return Groups.AddToGroupAsync(Context.ConnectionId, VehicleGroup(vehicleId));
    }

    public Task UnsubscribeVehicle(string vehicleId)
    {
        Validate(vehicleId);
        return Groups.RemoveFromGroupAsync(Context.ConnectionId, VehicleGroup(vehicleId));
    }

    private static void Validate(string vehicleId)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Length > MaxVehicleIdLength)
            throw new HubException("Geçersiz araç kimliği");
    }
}

/// <summary>Sunucunun istemciye ittiği mesaj adları (plan 6.2). Panel aynı adları dinler.</summary>
public static class LiveMessages
{
    public const string VehiclePresenceChanged = "VehiclePresenceChanged";
    public const string VehicleTick = "VehicleTick";
    public const string MissionStateChanged = "MissionStateChanged";
    public const string CommandAcknowledged = "CommandAcknowledged";
    public const string AlarmRaised = "AlarmRaised";
    public const string AlarmCleared = "AlarmCleared";
    public const string AlarmAcknowledged = "AlarmAcknowledged";
    public const string SyncBatchApplied = "SyncBatchApplied";
}
