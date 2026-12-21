using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Identity.Controllers;

/// <summary>MVC Controller: denetim kaydı (UC-13, FR-15). Yalnız admin.</summary>
[ApiController]
[Route("api/audit")]
[Authorize(Policy = Policies.Admin)]
public sealed class AuditController(IAuditQueries audit) : ControllerBase
{
    public const int MaxLimit = 500;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> List(
        [FromQuery] int limit = 100, [FromQuery] string? action = null, [FromQuery] string? actor = null,
        [FromQuery] long? before = null, CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxLimit)
            return Problem(statusCode: 400, title: "Geçersiz limit", detail: $"1-{MaxLimit} arası olmalı");
        return Ok(await audit.ListAsync(limit, action, actor, before, ct));
    }
}
