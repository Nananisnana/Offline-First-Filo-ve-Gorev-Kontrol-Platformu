using System.Text.Json;

namespace FleetControl.SharedKernel.EventStore;

/// <summary>
/// Olay kaydı satırının senkron biçimi. Saha örneği satırı olduğu gibi (sürüm, olay kimliği, kayıt zamanı dahil)
/// gönderir; bulut <see cref="IEventStore.AppendRawAsync"/> ile aynı satırı yazar. <c>global_seq</c> gönderilmez:
/// her örnek kendi sırasını verir.
/// </summary>
public static class StoredEventJson
{
    private sealed record Wire(
        Guid EventId, Guid StreamId, int Version, string EventType, JsonElement Payload, EventMetadata Metadata,
        DateTimeOffset OccurredAt, DateTimeOffset RecordedAt);

    public static JsonElement ToJson(StoredEvent e) => JsonSerializer.SerializeToElement(
        new Wire(e.EventId, e.StreamId, e.Version, e.EventType, e.Payload, e.Metadata, e.OccurredAt, e.RecordedAt),
        EventTypeRegistry.JsonOptions);

    /// <exception cref="FormatException">Zorunlu alan eksik ya da tip yanlış.</exception>
    public static StoredEvent FromJson(JsonElement json)
    {
        Wire? w;
        try
        {
            w = json.Deserialize<Wire>(EventTypeRegistry.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Olay satırı çözülemedi: {ex.Message}", ex);
        }

        if (w is null || w.EventId == Guid.Empty || w.StreamId == Guid.Empty || w.Version <= 0
            || string.IsNullOrEmpty(w.EventType) || w.Metadata is null || w.Payload.ValueKind != JsonValueKind.Object
            || w.OccurredAt == default || w.RecordedAt == default)
            throw new FormatException(
                "Olay satırında eventId, streamId, version, eventType, payload, metadata, occurredAt ve recordedAt zorunlu");

        return new StoredEvent(0, w.EventId, w.StreamId, w.Version, w.EventType, w.Payload.Clone(), w.Metadata,
            w.OccurredAt, w.RecordedAt);
    }
}
