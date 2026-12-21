using System.Text.Json.Serialization;
using FleetControl.Modules.Telemetry.Domain;
using FleetControl.SharedKernel.Messaging;

namespace FleetControl.Modules.Telemetry.Application;

/// <summary><c>fleet/{vehicleId}/telemetry</c> mesajı (şema v1; kaynak: ajandaki pydantic modeli).</summary>
internal sealed record TelemetryMessage(int V, string VehicleId, long SentAt, IReadOnlyList<SampleDto> Samples);

internal sealed record SampleDto(long Seq, long Ts, MetricsDto M);

internal sealed record MetricsDto(
    [property: JsonPropertyName("battery_pct")] double BatteryPct,
    [property: JsonPropertyName("depth_m")] double DepthM,
    [property: JsonPropertyName("heading_deg")] double HeadingDeg,
    [property: JsonPropertyName("speed_mps")] double SpeedMps,
    [property: JsonPropertyName("pos_x")] double PosX,
    [property: JsonPropertyName("pos_y")] double PosY,
    [property: JsonPropertyName("temp_c")] double TempC);

internal static class TelemetryMessageMapper
{
    public const int SupportedVersion = 1;

    /// <summary>
    /// Mesajı satırlara çevirir. Araç kimliği yükten değil konudan alınır: broker ACL'i bir aracın
    /// yalnız kendi konusuna yazabilmesini garanti eder, yükteki kimlik bu garantiyi taşımaz.
    /// </summary>
    public static IReadOnlyList<TelemetryRow> ToRows(string topicVehicleId, TelemetryMessage message)
    {
        if (message.V != SupportedVersion)
            throw new InvalidDataException($"Desteklenmeyen telemetri şema sürümü: {message.V}");
        if (!string.Equals(message.VehicleId, topicVehicleId, StringComparison.Ordinal))
            throw new InvalidDataException($"Yükteki araç kimliği ({message.VehicleId}) konuyla ({topicVehicleId}) uyuşmuyor");
        if (message.Samples is null || message.Samples.Count == 0)
            throw new InvalidDataException("Telemetri mesajında örnek yok");

        var rows = new List<TelemetryRow>(message.Samples.Count);
        foreach (var s in message.Samples)
        {
            if (s.Seq < 1) throw new InvalidDataException($"Geçersiz seq: {s.Seq}");
            rows.Add(new TelemetryRow(
                topicVehicleId, s.Seq, MqttJson.FromEpochMs(s.Ts),
                (float)s.M.BatteryPct, (float)s.M.DepthM, (float)s.M.HeadingDeg, (float)s.M.SpeedMps,
                (float)s.M.PosX, (float)s.M.PosY, (float)s.M.TempC));
        }
        return rows;
    }
}
