using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.Logging;
using Integration = FleetControl.Contracts.Alarms;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// Araçtan gelen alarm olgusunu kayda ekler (yinelemeye dayanıklı: aynı <c>eventId</c> ikinci kez eklenmez) ve
/// duyurur. Başka bir aracın alarmına ait olgu kayda girmez: araç yalnız kendi alarmını oluşturup temizleyebilir.
/// </summary>
internal sealed class AlarmFactService(
    IAlarmRepository alarms, IAlarmReadModel readModel, IEventBus bus, ILogger<AlarmFactService> logger)
{
    public async Task<bool> RecordAsync(string vehicleId, Guid eventId, Guid alarmId, IDomainEvent fact, CancellationToken ct)
    {
        var owner = await readModel.FindVehicleAsync(alarmId, ct);
        var known = owner is not null;
        if (known && !string.Equals(owner, vehicleId, StringComparison.Ordinal))
        {
            logger.LogWarning("Alarm olgusu yok sayıldı: {Type} alarm {AlarmId} {Owner} aracına ait (gönderen {VehicleId})",
                fact.GetType().Name, alarmId, owner, vehicleId);
            return false;
        }
        if (!known && fact is not AlarmRaised)
        {
            logger.LogWarning("Bilinmeyen alarm için olgu yok sayıldı: {Type} {AlarmId} (gönderen {VehicleId})",
                fact.GetType().Name, alarmId, vehicleId);
            return false;
        }

        if (!await alarms.RecordFactAsync(alarmId, eventId, fact, new EventMetadata(EventSources.Agent, vehicleId), ct))
        {
            logger.LogDebug("Yinelenen alarm olgusu atlandı: {EventId}", eventId);
            return false;
        }

        switch (fact)
        {
            case AlarmRaised r:
                logger.LogInformation(
                    "Alarm: {VehicleId} {RuleId} {Metric}={Value} ({Op} {Threshold}); araçta oluşma {RaisedAt:o}",
                    vehicleId, r.RuleId, r.Metric, r.Value, r.Op, r.Threshold, r.OccurredAt);
                await bus.PublishAsync(new Integration.AlarmRaised(alarmId, vehicleId, r.RuleId, r.Severity, r.Metric,
                    r.Value, r.Threshold, r.OccurredAt), ct);
                break;
            case AlarmCleared c:
                await bus.PublishAsync(new Integration.AlarmCleared(alarmId, vehicleId, c.OccurredAt), ct);
                break;
        }

        return true;
    }
}
