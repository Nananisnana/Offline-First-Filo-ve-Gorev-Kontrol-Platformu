using System.Text.Json;
using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

/// <summary><c>fleet/{vehicleId}/cmd</c> mesajı (şema v1, plan 6.4). Zamanlar epoch milisaniye.</summary>
internal sealed record CommandMessage(
    int V, Guid CmdId, string Type, long IssuedAt, long ExpiresAt, string IssuedBy, JsonElement Args)
{
    public const int SchemaVersion = 1;

    public static CommandMessage From(VehicleCommand c)
    {
        using var args = JsonDocument.Parse(c.ArgsJson);
        return new CommandMessage(SchemaVersion, c.CmdId, c.Type, c.IssuedAt.ToUnixTimeMilliseconds(),
            c.ExpiresAt.ToUnixTimeMilliseconds(), c.IssuedBy, args.RootElement.Clone());
    }
}

/// <summary><c>fleet/{vehicleId}/cmd-ack</c> mesajı (şema v1).</summary>
internal sealed record CommandAckMessage(int V, Guid CmdId, string VehicleId, string Status, long At, string? Detail)
{
    public const int SchemaVersion = 1;
    public const string Duplicate = "duplicate";

    /// <summary>Araç onay durumunu alan durumuna çevirir; <c>duplicate</c> ve bilinmeyen değerler için false.</summary>
    public bool TryGetStatus(out CommandStatus status)
    {
        status = Status switch
        {
            "accepted" => CommandStatus.Accepted,
            "executed" => CommandStatus.Executed,
            "failed" => CommandStatus.Failed,
            "rejected" => CommandStatus.Rejected,
            "expired" => CommandStatus.Expired,
            _ => CommandStatus.Pending,
        };
        return status != CommandStatus.Pending;
    }
}

internal static class CommandStatusNames
{
    public static string ToWire(this CommandStatus s) => s.ToString().ToLowerInvariant();
}
