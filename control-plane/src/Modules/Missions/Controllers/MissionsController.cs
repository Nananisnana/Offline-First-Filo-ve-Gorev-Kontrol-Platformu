using FleetControl.Contracts.Identity;
using FleetControl.Modules.Missions.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FleetControl.Modules.Missions.Controllers;

/// <summary>
/// MVC Controller: görev uçları. İş kuralı yoktur; isteği <see cref="IMissionService"/>'e devreder,
/// alan hatalarını <see cref="MissionProblemsAttribute"/> HTTP durumuna çevirir.
/// Araç komutu gerektiren işlemler 202 döner: sonuç aracın bildireceği olayla gelir.
/// Okuma viewer+, değişiklik operator+ (ADR-11).
/// </summary>
[ApiController]
[Route("api/missions")]
[MissionProblems]
public sealed class MissionsController(IMissionService missions, IMissionQueries queries) : ControllerBase
{
    public const int MaxListLimit = 500;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MissionDto>>> List(
        [FromQuery] string? vehicleId, [FromQuery] string? state, [FromQuery] int limit = 100, CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxListLimit)
            return Problem(statusCode: 400, title: "Geçersiz limit", detail: $"1-{MaxListLimit} arası olmalı");
        if (state is not null && !MissionStatusNames.TryParse(state, out _))
            return Problem(statusCode: 400, title: "Geçersiz durum", detail: state);
        return Ok(await queries.ListAsync(vehicleId, state?.ToLowerInvariant(), limit, ct));
    }

    [HttpPost]
    [Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<MissionDetailDto>> Create(CreateMissionRequest request, CancellationToken ct)
    {
        var id = await missions.CreateAsync(request.Name, request.Waypoints, ct);
        return CreatedAtAction(nameof(Get), new { missionId = id }, await queries.GetAsync(id, ct));
    }

    [HttpGet("{missionId:guid}")]
    public async Task<ActionResult<MissionDetailDto>> Get(Guid missionId, CancellationToken ct) =>
        await queries.GetAsync(missionId, ct) is { } mission
            ? Ok(mission)
            : Problem(statusCode: 404, title: "Görev bulunamadı", detail: missionId.ToString());

    [HttpPost("{missionId:guid}/assign")]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Assign(Guid missionId, AssignMissionRequest request, CancellationToken ct) =>
        Accepted(new { missionId, cmdId = await missions.AssignAsync(missionId, request.VehicleId, ct) });

    [HttpPost("{missionId:guid}/start")]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Start(Guid missionId, CancellationToken ct) =>
        Accepted(new { missionId, cmdId = await missions.StartAsync(missionId, ct) });

    [HttpPost("{missionId:guid}/pause")]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Pause(Guid missionId, CancellationToken ct) =>
        Accepted(new { missionId, cmdId = await missions.PauseAsync(missionId, ct) });

    [HttpPost("{missionId:guid}/resume")]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Resume(Guid missionId, CancellationToken ct) =>
        Accepted(new { missionId, cmdId = await missions.ResumeAsync(missionId, ct) });

    [HttpPost("{missionId:guid}/abort")]
    [Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Abort(
        Guid missionId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AbortMissionRequest? request,
        CancellationToken ct)
    {
        var result = await missions.AbortAsync(missionId, request?.Reason, ct);
        return Accepted(new { missionId, result.CmdId, result.State, result.Outcome });
    }

    [HttpGet("{missionId:guid}/replay")]
    public async Task<ActionResult<MissionReplayDto>> Replay(Guid missionId, CancellationToken ct) =>
        await queries.ReplayAsync(missionId, ct) is { } replay
            ? Ok(replay)
            : Problem(statusCode: 404, title: "Görev bulunamadı", detail: missionId.ToString());
}

public sealed record CreateMissionRequest(string Name, IReadOnlyList<WaypointDto> Waypoints);

public sealed record AssignMissionRequest(string VehicleId);

public sealed record AbortMissionRequest(string? Reason);
