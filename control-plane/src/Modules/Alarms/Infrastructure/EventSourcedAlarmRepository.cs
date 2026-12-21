using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>Repository: alarm = olay akışı (SharedKernel'deki aynı <see cref="PostgresEventStore"/>, <c>alarms</c> şeması).</summary>
internal sealed class EventSourcedAlarmRepository([FromKeyedServices(AlarmsModule.Schema)] IEventStore store)
    : IAlarmRepository
{
    public async Task<Alarm?> LoadAsync(Guid alarmId, CancellationToken ct)
    {
        var stream = await store.ReadStreamAsync(alarmId, ct);
        if (stream.Count == 0) return null;
        var alarm = Alarm.Rehydrate(alarmId, stream.Select(AlarmEventTypes.Registry.Deserialize));
        return alarm.Exists ? alarm : null;
    }

    public async Task SaveAsync(Alarm alarm, EventMetadata metadata, CancellationToken ct)
    {
        if (alarm.UncommittedEvents.Count == 0) return;
        var events = alarm.UncommittedEvents.Select(e => new NewEvent(Guid.NewGuid(), e, metadata)).ToList();
        await store.AppendAsync(alarm.Id, alarm.PersistedVersion, events, ct);
        alarm.MarkCommitted();
    }

    public async Task<bool> RecordFactAsync(
        Guid alarmId, Guid eventId, IDomainEvent fact, EventMetadata metadata, CancellationToken ct) =>
        (await store.AppendFactAsync(alarmId, new NewEvent(eventId, fact, metadata), ct)).Appended;
}
