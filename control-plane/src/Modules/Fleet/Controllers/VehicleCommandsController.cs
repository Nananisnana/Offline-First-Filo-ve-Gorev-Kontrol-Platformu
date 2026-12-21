using System.Text.Json;
using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Identity;
using FleetControl.Modules.Fleet.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Fleet.Controllers;

/// <summary>
/// MVC Controller: aracın komut geçmişi ve elle komut gönderme. Görev komutları (<c>mission.*</c>) bu uçtan
/// gönderilemez: görevin durum makinesini atlamamaları için yalnız görev uçlarından çıkarlar.
/// </summary>
[ApiController]
[Route("api/vehicles/{vehicleId}/commands")]
public sealed class VehicleCommandsController(
    ICommandQueries queries, ICommandDispatcher dispatcher, IFleetQueries vehicles, ICurrentUser user) : ControllerBase
{
    public const int DefaultTtlSeconds = 60;
    public const int MaxListLimit = 200;

    public static readonly IReadOnlySet<string> ManualTypes = new HashSet<string>
    {
        CommandTypes.VehicleStop, CommandTypes.VehicleSurface, CommandTypes.AgentPing,
    };

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CommandDto>>> List(
        string vehicleId, [FromQuery] int limit = 50, CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxListLimit)
            return Problem(statusCode: 400, title: "Geçersiz limit", detail: $"1-{MaxListLimit} arası olmalı");
        return Ok(await queries.ListAsync(vehicleId, limit, ct));
    }

    [HttpPost]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Send(string vehicleId, SendCommandRequest request, CancellationToken ct)
    {
        if (!ManualTypes.Contains(request.Type))
            return Problem(statusCode: 400, title: "Bu uçtan gönderilemeyen komut",
                detail: $"İzinli tipler: {string.Join(", ", ManualTypes)}; görev komutları /api/missions uçlarından");
        if (await vehicles.GetAsync(vehicleId, ct) is null)
            return Problem(statusCode: 404, title: "Araç bulunamadı", detail: vehicleId);

        try
        {
            var ttl = TimeSpan.FromSeconds(request.TtlSeconds ?? DefaultTtlSeconds);
            var args = request.Args is { ValueKind: JsonValueKind.Object } a ? (object)a : new { };
            var cmdId = await dispatcher.SendAsync(vehicleId, request.Type, args, ttl, user.Email ?? "anonymous", ct);
            return Accepted(new { cmdId });
        }
        catch (CommandRejectedException ex)
        {
            return Problem(statusCode: 400, title: "Geçersiz komut", detail: ex.Message);
        }
    }
}

public sealed record SendCommandRequest(string Type, JsonElement? Args, int? TtlSeconds);
