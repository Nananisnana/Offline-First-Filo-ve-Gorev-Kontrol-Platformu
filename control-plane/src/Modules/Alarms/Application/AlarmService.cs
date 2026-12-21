using FleetControl.Contracts.Identity;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Diagnostics;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.EventStore;
using FleetControl.SharedKernel.Time;
using Integration = FleetControl.Contracts.Alarms;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// Alarm onayı (UC-11): alarmı yükle → yalnız <c>raised</c> durumunda onaylanır → beklenen sürümle ekle
/// (bu arada araçtan temizleme geldiyse <see cref="ConcurrencyException"/> → 409) → denetim kaydı → duyuru.
/// </summary>
internal sealed class AlarmService(
    IAlarmRepository alarms,
    IAlarmReadModel readModel,
    IAuditWriter audit,
    ICurrentUser user,
    ICorrelationContext correlation,
    IEventBus bus,
    IClock clock) : IAlarmService
{
    public async Task<AlarmDto> AcknowledgeAsync(Guid alarmId, CancellationToken ct)
    {
        var alarm = await alarms.LoadAsync(alarmId, ct) ?? throw new AlarmNotFoundException(alarmId);
        var actor = user.Email ?? "anonymous";
        var at = clock.UtcNow;
        alarm.Acknowledge(actor, at);
        await alarms.SaveAsync(alarm, new EventMetadata(EventSources.Server, alarm.VehicleId, user.UserId ?? actor,
            correlation.CorrelationId), ct);

        await audit.WriteAsync("alarm.ack", $"alarm:{alarmId}", new { alarm.VehicleId, alarm.RuleId }, ct);
        await bus.PublishAsync(new Integration.AlarmAcknowledged(alarmId, alarm.VehicleId, actor, at), ct);
        return await readModel.GetAsync(alarmId, ct) ?? throw new AlarmNotFoundException(alarmId);
    }
}
