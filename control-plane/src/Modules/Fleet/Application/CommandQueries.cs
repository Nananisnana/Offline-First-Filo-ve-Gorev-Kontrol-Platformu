using System.Text.Json;
using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>Panelin komut geçmişi satırı.</summary>
public sealed record CommandDto(
    Guid CmdId,
    string VehicleId,
    string Type,
    JsonElement Args,
    string IssuedBy,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    string Status,
    string? AckDetail,
    DateTimeOffset UpdatedAt);

public interface ICommandQueries
{
    Task<IReadOnlyList<CommandDto>> ListAsync(string vehicleId, int limit, CancellationToken ct);
}

internal sealed class CommandQueries(ICommandRepository commands) : ICommandQueries
{
    public async Task<IReadOnlyList<CommandDto>> ListAsync(string vehicleId, int limit, CancellationToken ct) =>
        (await commands.ListForVehicleAsync(vehicleId, limit, ct)).Select(ToDto).ToList();

    internal static CommandDto ToDto(VehicleCommand c)
    {
        using var args = JsonDocument.Parse(c.ArgsJson);
        return new CommandDto(c.CmdId, c.VehicleId, c.Type, args.RootElement.Clone(), c.IssuedBy, c.IssuedAt,
            c.ExpiresAt, c.Status.ToWire(), c.AckDetail, c.UpdatedAt);
    }
}
