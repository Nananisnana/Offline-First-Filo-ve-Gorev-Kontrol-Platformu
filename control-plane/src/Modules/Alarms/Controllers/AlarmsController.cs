using FleetControl.Contracts.Identity;
using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Alarms.Controllers;

/// <summary>MVC Controller: alarm listesi (UC-10, viewer+) ve onay (UC-11, operator+).</summary>
[ApiController]
[Route("api/alarms")]
[AlarmProblems]
public sealed class AlarmsController(IAlarmQueries queries, IAlarmService alarms) : ControllerBase
{
    public const int MaxListLimit = 500;

    /// <param name="state"><c>raised</c>, <c>acknowledged</c>, <c>cleared</c> ya da <c>open</c> (temizlenmemiş).</param>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AlarmDto>>> List(
        [FromQuery] string? state, [FromQuery] string? vehicleId, [FromQuery] int limit = 100, CancellationToken ct = default)
    {
        if (limit is < 1 or > MaxListLimit)
            return Problem(statusCode: 400, title: "Geçersiz limit", detail: $"1-{MaxListLimit} arası olmalı");
        var normalized = state?.ToLowerInvariant();
        if (normalized is not null && normalized != "open" && !AlarmStatusNames.TryParse(normalized, out _))
            return Problem(statusCode: 400, title: "Geçersiz durum", detail: state);
        return Ok(await queries.ListAsync(normalized, vehicleId, limit, ct));
    }

    [HttpGet("{alarmId:guid}")]
    public async Task<ActionResult<AlarmDetailDto>> Get(Guid alarmId, CancellationToken ct) =>
        await queries.GetAsync(alarmId, ct) is { } alarm
            ? Ok(alarm)
            : Problem(statusCode: 404, title: "Alarm bulunamadı", detail: alarmId.ToString());

    [HttpPost("{alarmId:guid}/ack")]
    [Authorize(Policy = Policies.Operator)]
    public Task<AlarmDto> Acknowledge(Guid alarmId, CancellationToken ct) => alarms.AcknowledgeAsync(alarmId, ct);
}
