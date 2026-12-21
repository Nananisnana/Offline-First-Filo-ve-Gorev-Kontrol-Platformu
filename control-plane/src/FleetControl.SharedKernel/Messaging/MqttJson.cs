using System.Text.Json;

namespace FleetControl.SharedKernel.Messaging;

/// <summary>MQTT mesajlarının JSON ayarları: camelCase, büyük/küçük harf duyarsız okuma (plan 6.4).</summary>
public static class MqttJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T? Deserialize<T>(ReadOnlyMemory<byte> payload) => JsonSerializer.Deserialize<T>(payload.Span, Options);

    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static DateTimeOffset FromEpochMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);
}
