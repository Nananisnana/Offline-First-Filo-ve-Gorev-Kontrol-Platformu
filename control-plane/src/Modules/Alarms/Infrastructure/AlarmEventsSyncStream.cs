using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>
/// `alarms.events` olay kaydının senkron akışı (ADR-07). Saha tarafında kaynak (`global_seq` imleci), bulut tarafında
/// alıcı: olaylar kendi sürümleri ve kimlikleriyle eklenir, projeksiyon aynı işlemde bulutun okuma modelini kurar.
/// Aynı `event_id` ikinci kez gelirse atlanır (yinelemeye dayanıklı alıcı).
/// </summary>
internal sealed class AlarmEventsSyncStream([FromKeyedServices(AlarmsModule.Schema)] IEventStore store)
    : ISyncSource, ISyncSink
{
    public const string Name = "alarm-events";

    public string Stream => Name;

    public async Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct)
    {
        var events = await store.ReadSettledAsync(request.AfterSeq, request.Max, request.SettleSeconds, ct);
        return events.Count == 0
            ? SyncBatch.Empty(Name, request.AfterSeq)
            : new SyncBatch(Name, request.AfterSeq, events[^1].GlobalSeq, [.. events.Select(StoredEventJson.ToJson)]);
    }

    public Task<long> PendingAsync(long afterSeq, CancellationToken ct) => store.CountAfterAsync(afterSeq, ct);

    public async Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct)
    {
        List<StoredEvent> events;
        try
        {
            events = [.. batch.Items.Select(StoredEventJson.FromJson)];
        }
        catch (FormatException ex)
        {
            throw new SyncPayloadException(ex.Message, ex);
        }

        var accepted = await store.AppendRawAsync(events, ct);
        return new SyncResult(accepted, events.Count - accepted);
    }
}
