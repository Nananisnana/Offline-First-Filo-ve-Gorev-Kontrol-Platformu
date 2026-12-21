namespace FleetControl.SharedKernel.Messaging;

/// <summary>MQTT konu adları tek yerde (DRY). Sözleşme: plan bölüm 6.4.</summary>
public static class MqttTopics
{
    public const string Root = "fleet";
    public const string Telemetry = "telemetry";
    public const string Events = "events";
    public const string State = "state";
    public const string CommandAck = "cmd-ack";
    public const string Command = "cmd";
    public const string Config = "config";

    public static string For(string vehicleId, string suffix) => $"{Root}/{vehicleId}/{suffix}";

    /// <summary><c>fleet/veh-01/telemetry</c> → ("veh-01", "telemetry"); biçim uymazsa false.</summary>
    public static bool TryParse(string topic, out string vehicleId, out string suffix)
    {
        vehicleId = suffix = string.Empty;
        var parts = topic.Split('/');
        if (parts.Length != 3 || parts[0] != Root || parts[1].Length == 0 || parts[2].Length == 0)
            return false;
        vehicleId = parts[1];
        suffix = parts[2];
        return true;
    }
}
