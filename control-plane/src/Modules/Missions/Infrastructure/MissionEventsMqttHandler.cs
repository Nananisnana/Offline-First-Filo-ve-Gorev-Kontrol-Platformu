using System.Text.Json;
using FleetControl.Modules.Missions.Application;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>
/// <c>fleet/+/events</c> içinden görev olaylarını alır (diğer tipler Telemetry ve Alarms'ındır),
/// kablo biçimini alan olayına çevirir ve <see cref="MissionFactService"/>'e verir.
/// Olayın <c>data</c>'sı en az <c>missionId</c> taşır; <c>WaypointReached</c> ayrıca <c>index</c>,
/// <c>MissionAborted</c>/<c>MissionFailed</c> ayrıca <c>reason</c>.
/// </summary>
internal sealed class MissionEventsMqttHandler(IServiceScopeFactory scopes, ILogger<MissionEventsMqttHandler> logger)
    : IMqttInboundHandler
{
    public string TopicSuffix => MqttTopics.Events;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var message = VehicleEventsMessage.Parse(vehicleId, payload);
        var missionEvents = message.Events.Where(e => MissionEventTypes.FromVehicle.Contains(e.Type)).ToList();
        if (missionEvents.Count == 0) return;

        await using var scope = scopes.CreateAsyncScope();
        var facts = scope.ServiceProvider.GetRequiredService<MissionFactService>();
        foreach (var e in missionEvents)
        {
            if (!TryMap(e, out var missionId, out var fact, out var error))
            {
                logger.LogWarning("Bozuk görev olayı atlandı: {Type} {EventId}: {Error}", e.Type, e.EventId, error);
                continue;
            }

            await facts.RecordAsync(vehicleId, e.EventId, missionId, fact, ct);
        }
    }

    internal static bool TryMap(VehicleEvent e, out Guid missionId, out IDomainEvent fact, out string? error)
    {
        missionId = Guid.Empty;
        fact = null!;
        error = null;
        if (e.Data.ValueKind != JsonValueKind.Object
            || !e.Data.TryGetProperty("missionId", out var id) || !id.TryGetGuid(out missionId))
        {
            error = "data.missionId yok ya da geçersiz";
            return false;
        }

        var at = e.OccurredAtUtc;
        DomainEvent? mapped = e.Type switch
        {
            nameof(MissionAccepted) => new MissionAccepted(),
            nameof(MissionStarted) => new MissionStarted(),
            nameof(WaypointReached) when e.Data.TryGetProperty("index", out var i) && i.TryGetInt32(out var index)
                => new WaypointReached(index),
            nameof(MissionPaused) => new MissionPaused(),
            nameof(MissionResumed) => new MissionResumed(),
            nameof(MissionCompleted) => new MissionCompleted(),
            nameof(MissionAborted) => new MissionAborted(Reason(e.Data)),
            nameof(MissionFailed) => new MissionFailed(Reason(e.Data)),
            _ => null,
        };
        if (mapped is null)
        {
            error = "eksik alan (index?)";
            return false;
        }

        fact = mapped with { OccurredAt = at };
        return true;
    }

    private static string Reason(JsonElement data) =>
        data.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
}
