using FleetControl.Contracts.Identity;
using FleetControl.Modules.Alarms.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Alarms.Controllers;

/// <summary>
/// MVC Controller: kural uçları (UC-09). Okuma herkese (viewer+), değişiklik operator+ (ADR-11).
/// Her değişiklik yapılandırma sürümünü artırır ve kural kümesi araçlara yayınlanır.
/// </summary>
[ApiController]
[Route("api/rules")]
[AlarmProblems]
public sealed class RulesController(IRuleService rules) : ControllerBase
{
    [HttpGet]
    public Task<RulesDto> List(CancellationToken ct) => rules.ListAsync(ct);

    [HttpGet("{ruleId}")]
    public async Task<ActionResult<RuleDto>> Get(string ruleId, CancellationToken ct) =>
        await rules.GetAsync(ruleId, ct) is { } rule
            ? Ok(rule)
            : Problem(statusCode: 404, title: "Kural bulunamadı", detail: ruleId);

    [HttpPost]
    [Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<RuleChangeDto>> Create(RuleRequest request, CancellationToken ct)
    {
        var result = await rules.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { ruleId = result.Rule!.Id }, result);
    }

    [HttpPut("{ruleId}")]
    [Authorize(Policy = Policies.Operator)]
    public Task<RuleChangeDto> Update(string ruleId, RuleRequest request, CancellationToken ct) =>
        rules.UpdateAsync(ruleId, request, ct);

    [HttpDelete("{ruleId}")]
    [Authorize(Policy = Policies.Operator)]
    public Task<RuleChangeDto> Delete(string ruleId, CancellationToken ct) => rules.DeleteAsync(ruleId, ct);
}
