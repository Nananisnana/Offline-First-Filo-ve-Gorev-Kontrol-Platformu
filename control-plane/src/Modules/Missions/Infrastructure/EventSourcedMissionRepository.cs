using FleetControl.Modules.Missions.Application;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>Repository: görev = olay akışı. Anlık görüntü yok; her yüklemede akış baştan uygulanır (ADR-04).</summary>
internal sealed class EventSourcedMissionRepository([FromKeyedServices(MissionsModule.Schema)] IEventStore store)
    : IMissionRepository
{
    public async Task<Mission?> LoadAsync(Guid missionId, CancellationToken ct)
    {
        var stream = await store.ReadStreamAsync(missionId, ct);
        if (stream.Count == 0) return null;
        var mission = Mission.Rehydrate(missionId, stream.Select(MissionEventTypes.Registry.Deserialize));
        return mission.Exists ? mission : null;
    }

    public async Task SaveAsync(Mission mission, EventMetadata metadata, CancellationToken ct)
    {
        if (mission.UncommittedEvents.Count == 0) return;
        var events = mission.UncommittedEvents.Select(e => new NewEvent(Guid.NewGuid(), e, metadata)).ToList();
        await store.AppendAsync(mission.Id, mission.PersistedVersion, events, ct);
        mission.MarkCommitted();
    }

    public async Task<bool> RecordFactAsync(
        Guid missionId, Guid eventId, IDomainEvent fact, EventMetadata metadata, CancellationToken ct) =>
        (await store.AppendFactAsync(missionId, new NewEvent(eventId, fact, metadata), ct)).Appended;
}
