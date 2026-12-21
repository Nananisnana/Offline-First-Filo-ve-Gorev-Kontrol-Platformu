using System.Text.Json;
using FleetControl.SharedKernel.Messaging;

namespace FleetControl.Modules.Telemetry.Application;

/// <summary>Araç outbox tavanını aştığında düşürdüğü telemetri aralığı.</summary>
internal sealed record DataDropped(Guid EventId, string VehicleId, long FromSeq, long ToSeq, int Count, string? Reason, DateTimeOffset OccurredAt)
{
    public const string EventType = "DataDropped";

    private sealed record Payload(long FromSeq, long ToSeq, int Count, string? Reason);

    public static DataDropped From(string vehicleId, VehicleEvent e)
    {
        var p = e.Data.Deserialize<Payload>(MqttJson.Options) ?? throw new InvalidDataException("DataDropped verisi boş");
        if (p.FromSeq < 1 || p.ToSeq < p.FromSeq)
            throw new InvalidDataException($"Geçersiz düşürme aralığı: {p.FromSeq}..{p.ToSeq}");
        return new DataDropped(e.EventId, vehicleId, p.FromSeq, p.ToSeq, p.Count, p.Reason, e.OccurredAtUtc);
    }
}

internal interface IDroppedRangeStore
{
    /// <summary>Yeni eklendiyse true; aynı <c>event_id</c> zaten varsa false.</summary>
    Task<bool> AddAsync(DataDropped drop, CancellationToken ct);
}
