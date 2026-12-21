namespace FleetControl.Host.Mqtt;

/// <summary><c>Mqtt__*</c> ortam değişkenleri.</summary>
internal sealed class MqttOptions
{
    public const string Section = "Mqtt";

    /// <summary>Bulut modunda ve bazı testlerde kapalıdır.</summary>
    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public string Username { get; set; } = "control-plane";
    public string? Password { get; set; }
    public string ClientId { get; set; } = "control-plane";
}
