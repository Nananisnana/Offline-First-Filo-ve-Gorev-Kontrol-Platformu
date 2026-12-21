using FleetControl.Modules.Fleet.Application;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Fleet.Controllers;

/// <summary>MVC Controller: araç listesi ve ayrıntısı.</summary>
[ApiController]
[Route("api/vehicles")]
public sealed class VehiclesController(IFleetQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<VehicleDto>>> List(CancellationToken ct) =>
        Ok(await queries.ListAsync(ct));

    [HttpGet("{vehicleId}")]
    public async Task<ActionResult<VehicleDto>> Get(string vehicleId, CancellationToken ct) =>
        await queries.GetAsync(vehicleId, ct) is { } vehicle
            ? Ok(vehicle)
            : Problem(statusCode: 404, title: "Araç bulunamadı", detail: vehicleId);
}
