using FleetControl.Contracts.Missions;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Missions.Application;

/// <summary>
/// Araçtan gelen görev olgusunu kayda ekler. Olgu, görevin atandığı araçtan gelmiyorsa ya da görev
/// bilinmiyorsa kayda girmez (o görev hakkında bir olgu değildir). Geçersiz geçişli olgular kayda girer,
/// durum değişmez (uyarıyı projeksiyon loglar).
/// </summary>
internal sealed class MissionFactService(
    IMissionRepository missions, IMissionReadModel readModel, IEventBus bus, ILogger<MissionFactService> logger)
{
    public async Task<bool> RecordAsync(
        string vehicleId, Guid eventId, Guid missionId, IDomainEvent fact, CancellationToken ct)
    {
        var (found, assignedTo) = await readModel.FindAssignmentAsync(missionId, ct);
        if (!found || !string.Equals(assignedTo, vehicleId, StringComparison.Ordinal))
        {
            logger.LogWarning(
                "Görev olgusu yok sayıldı: {Type} görev {MissionId} {Reason} (gönderen {VehicleId})",
                fact.GetType().Name, missionId, found ? $"{assignedTo ?? "atanmamış"} aracına ait" : "bilinmiyor", vehicleId);
            return false;
        }

        var metadata = new EventMetadata(EventSources.Agent, vehicleId);
        if (!await missions.RecordFactAsync(missionId, eventId, fact, metadata, ct))
        {
            logger.LogDebug("Yinelenen görev olgusu atlandı: {EventId}", eventId);
            return false;
        }

        var mission = await missions.LoadAsync(missionId, ct);
        if (mission is not null)
        {
            await bus.PublishAsync(new MissionStateChanged(mission.Id, mission.VehicleId, mission.Status.ToWire(),
                mission.CurrentWaypoint, mission.Version), ct);
        }

        return true;
    }
}
