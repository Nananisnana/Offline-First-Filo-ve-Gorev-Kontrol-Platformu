using System.Text.Json;
using FleetControl.SharedKernel.Domain;

namespace FleetControl.SharedKernel.EventStore;

/// <summary>Olayın kim/ne tarafından üretildiği (<c>metadata</c> sütunu).</summary>
/// <param name="Source"><see cref="EventSources.Agent"/> ya da <see cref="EventSources.Server"/>.</param>
public sealed record EventMetadata(string Source, string? VehicleId = null, string? UserId = null, string? CorrelationId = null);

public static class EventSources
{
    public const string Agent = "agent";
    public const string Server = "server";
}

/// <summary>Kayda eklenecek olay. <paramref name="EventId"/> tekillik anahtarıdır (araç ya da sunucu üretir).</summary>
public sealed record NewEvent(Guid EventId, IDomainEvent Data, EventMetadata Metadata);

/// <summary>Olay kaydının bir satırı.</summary>
public sealed record StoredEvent(
    long GlobalSeq,
    Guid EventId,
    Guid StreamId,
    int Version,
    string EventType,
    JsonElement Payload,
    EventMetadata Metadata,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt);

/// <summary><c>AppendFactAsync</c> sonucu: aynı <c>event_id</c> daha önce eklendiyse <see cref="Appended"/> false.</summary>
public sealed record FactAppendResult(bool Appended, StoredEvent? Event)
{
    public static readonly FactAppendResult Duplicate = new(false, null);
}

/// <summary>Beklenen sürüm kayıttakiyle uyuşmadı: akışa bu arada başka bir olay eklendi.</summary>
public sealed class ConcurrencyException(Guid streamId, int expected, int actual)
    : Exception($"Akış {streamId}: beklenen sürüm {expected}, kayıttaki {actual}")
{
    public Guid StreamId { get; } = streamId;
    public int Expected { get; } = expected;
    public int Actual { get; } = actual;
}

public sealed class UnknownEventTypeException(string eventType)
    : Exception($"Bilinmeyen olay tipi: {eventType}");
