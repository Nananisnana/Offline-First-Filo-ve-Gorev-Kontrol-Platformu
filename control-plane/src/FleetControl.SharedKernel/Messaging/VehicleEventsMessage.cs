using System.Text.Json;

namespace FleetControl.SharedKernel.Messaging;

/// <summary>
/// <c>fleet/{vehicleId}/events</c> mesajının zarfı (plan 6.4). Aynı mesajı birden çok modül okur
/// (Telemetry <c>DataDropped</c>'i, Missions görev olaylarını, Alarms alarm olaylarını); her modül
/// yalnız kendi olay tiplerini süzer ve <see cref="VehicleEvent.Data"/>'yı kendi tipine çevirir.
/// </summary>
public sealed record VehicleEventsMessage(int V, string VehicleId, IReadOnlyList<VehicleEvent> Events)
{
    public const int SupportedVersion = 1;

    /// <summary>Şema sürümünü ve konudaki araç kimliğiyle gövdedekinin aynı olduğunu denetler.</summary>
    public static VehicleEventsMessage Parse(string topicVehicleId, ReadOnlyMemory<byte> payload)
    {
        var message = MqttJson.Deserialize<VehicleEventsMessage>(payload)
            ?? throw new InvalidDataException("Boş events mesajı");
        if (message.V != SupportedVersion)
            throw new InvalidDataException($"Desteklenmeyen events şema sürümü: {message.V}");
        if (!string.Equals(message.VehicleId, topicVehicleId, StringComparison.Ordinal))
            throw new InvalidDataException($"Konu aracı ({topicVehicleId}) ile gövde aracı ({message.VehicleId}) farklı");
        return message with { Events = message.Events ?? [] };
    }
}

/// <summary>Araçta oluşmuş tek bir olgu. <see cref="EventId"/> araçta üretilir; tekillik anahtarıdır.</summary>
public sealed record VehicleEvent(Guid EventId, long Seq, string Type, long OccurredAt, JsonElement Data)
{
    public DateTimeOffset OccurredAtUtc => MqttJson.FromEpochMs(OccurredAt);
}
