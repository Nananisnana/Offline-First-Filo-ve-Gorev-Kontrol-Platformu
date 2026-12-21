using FleetControl.Modules.Telemetry.Application;
using FleetControl.SharedKernel.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary><c>fleet/+/events</c> içinden yalnız <c>DataDropped</c> olaylarını alır; diğer tipler başka modüllerindir.</summary>
internal sealed class DataDroppedMqttHandler(IServiceScopeFactory scopes, ILogger<DataDroppedMqttHandler> logger)
    : IMqttInboundHandler
{
    public string TopicSuffix => MqttTopics.Events;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var message = VehicleEventsMessage.Parse(vehicleId, payload);
        var drops = message.Events.Where(e => e.Type == DataDropped.EventType).ToList();
        if (drops.Count == 0) return;

        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IDroppedRangeStore>();
        foreach (var e in drops)
        {
            var drop = DataDropped.From(vehicleId, e);
            if (await store.AddAsync(drop, ct))
                logger.LogWarning(
                    "Araç telemetri düşürdü: {VehicleId} seq {FromSeq}..{ToSeq} ({Count} örnek, {Reason})",
                    vehicleId, drop.FromSeq, drop.ToSeq, drop.Count, drop.Reason);
        }
    }
}

internal sealed class EfDroppedRangeStore(TelemetryDbContext db) : IDroppedRangeStore
{
    public async Task<bool> AddAsync(DataDropped d, CancellationToken ct)
    {
        var rows = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO telemetry.dropped_ranges (event_id, vehicle_id, from_seq, to_seq, count, reason, occurred_at)
            VALUES ({d.EventId}, {d.VehicleId}, {d.FromSeq}, {d.ToSeq}, {d.Count}, {d.Reason}, {d.OccurredAt.UtcDateTime})
            ON CONFLICT (event_id) DO NOTHING
            """, ct);
        return rows == 1;
    }
}
