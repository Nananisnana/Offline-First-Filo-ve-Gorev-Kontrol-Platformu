using System.Text.Json.Serialization;

namespace FleetControl.SharedKernel.Domain;

/// <summary>
/// Bir aggregate'in geçmişindeki tek bir olgu (olay kaydının satırı). Integration event'ten farkı:
/// modülün içinde kalır, kalıcıdır ve aggregate'in durumu bu olaylardan yeniden kurulur (ADR-04).
/// </summary>
public interface IDomainEvent
{
    /// <summary>Olayın oluştuğu an (araç olayıysa araçtaki an).</summary>
    DateTimeOffset OccurredAt { get; }
}

/// <summary>
/// Alan olaylarının ortak tabanı. <see cref="OccurredAt"/> JSON gövdesine yazılmaz: olay kaydında
/// ayrı bir sütundur (<c>occurred_at</c>) ve okunurken <see cref="EventStore.EventTypeRegistry"/> geri koyar.
/// </summary>
public abstract record DomainEvent : IDomainEvent
{
    [JsonIgnore]
    public DateTimeOffset OccurredAt { get; init; }
}
