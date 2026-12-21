using System.Text.Json;
using FleetControl.SharedKernel.Domain;

namespace FleetControl.SharedKernel.EventStore;

/// <summary>
/// Olay tipi adı ↔ CLR tipi eşlemesi. Kayıtta tip adı (<c>event_type</c>) saklanır, sınıf adı değişse de
/// kayıttaki ad değişmez. Gövde camelCase JSON'dır; <see cref="IDomainEvent.OccurredAt"/> ayrı sütundan geri konur.
/// </summary>
public sealed class EventTypeRegistry
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, Type> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _byType = [];

    public EventTypeRegistry Register<T>(string? name = null) where T : DomainEvent
    {
        var eventType = name ?? typeof(T).Name;
        if (!_byName.TryAdd(eventType, typeof(T)) || !_byType.TryAdd(typeof(T), eventType))
            throw new InvalidOperationException($"Olay tipi iki kez kaydedildi: {eventType}");
        return this;
    }

    public IReadOnlyCollection<string> Names => _byName.Keys;

    public bool IsKnown(string eventType) => _byName.ContainsKey(eventType);

    public string NameOf(IDomainEvent e) =>
        _byType.TryGetValue(e.GetType(), out var name)
            ? name
            : throw new UnknownEventTypeException(e.GetType().Name);

    public string Serialize(IDomainEvent e) => JsonSerializer.Serialize(e, e.GetType(), JsonOptions);

    public DomainEvent Deserialize(string eventType, JsonElement payload, DateTimeOffset occurredAt)
    {
        if (!_byName.TryGetValue(eventType, out var type))
            throw new UnknownEventTypeException(eventType);
        var e = (DomainEvent?)payload.Deserialize(type, JsonOptions)
                ?? throw new InvalidDataException($"Boş olay gövdesi: {eventType}");
        // 'with' taban kayıt üzerinden de çalışır: çalışma zamanı tipi korunur
        return e with { OccurredAt = occurredAt };
    }

    public DomainEvent Deserialize(StoredEvent stored) =>
        Deserialize(stored.EventType, stored.Payload, stored.OccurredAt);
}
