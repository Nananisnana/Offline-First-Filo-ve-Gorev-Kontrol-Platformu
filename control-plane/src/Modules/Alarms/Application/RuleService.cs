using FleetControl.Contracts.Identity;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Time;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// Kural kullanım senaryoları (UC-09). Her değişiklik: doğrula → kaydet + sürümü artır (tek işlem) →
/// denetim kaydı → araçlara yeni kural kümesini yayınla (retained <c>config</c>, arka planda).
/// </summary>
internal sealed class RuleService(
    IRuleRepository rules,
    IConfigPublishQueue publisher,
    IAuditWriter audit,
    IClock clock,
    ILogger<RuleService> logger) : IRuleService
{
    private static readonly RuleRequestValidator CreateValidator = new(requireId: true);
    private static readonly RuleRequestValidator UpdateValidator = new(requireId: false);

    public async Task<RulesDto> ListAsync(CancellationToken ct)
    {
        var all = await rules.ListAsync(ct);
        return new RulesDto(await rules.GetConfigVersionAsync(ct), all.Select(ToDto).ToList());
    }

    public async Task<RuleDto?> GetAsync(string ruleId, CancellationToken ct) =>
        await rules.FindAsync(ruleId, ct) is { } rule ? ToDto(rule) : null;

    public async Task<RuleChangeDto> CreateAsync(RuleRequest request, CancellationToken ct)
    {
        await CreateValidator.ValidateAndThrowAsync(request, ct);
        var ruleId = request.Id!;
        if (await rules.FindAsync(ruleId, ct) is not null) throw new RuleAlreadyExistsException(ruleId);

        var rule = AlarmRule.Create(ruleId, request.ToSpec(), clock.UtcNow);
        rules.Add(rule);
        var version = await rules.SaveAndBumpVersionAsync(ct);
        await AfterChangeAsync("rule.create", rule, version, ct);
        return new RuleChangeDto(ToDto(rule), version);
    }

    public async Task<RuleChangeDto> UpdateAsync(string ruleId, RuleRequest request, CancellationToken ct)
    {
        await UpdateValidator.ValidateAndThrowAsync(request, ct);
        var rule = await rules.FindAsync(ruleId, ct) ?? throw new RuleNotFoundException(ruleId);
        rule.Update(request.ToSpec(), clock.UtcNow);
        var version = await rules.SaveAndBumpVersionAsync(ct);
        await AfterChangeAsync("rule.update", rule, version, ct);
        return new RuleChangeDto(ToDto(rule), version);
    }

    public async Task<RuleChangeDto> DeleteAsync(string ruleId, CancellationToken ct)
    {
        var rule = await rules.FindAsync(ruleId, ct) ?? throw new RuleNotFoundException(ruleId);
        rules.Remove(rule);
        var version = await rules.SaveAndBumpVersionAsync(ct);
        await AfterChangeAsync("rule.delete", rule, version, ct);
        return new RuleChangeDto(null, version);
    }

    private async Task AfterChangeAsync(string action, AlarmRule rule, int version, CancellationToken ct)
    {
        logger.LogInformation("Kural değişti: {Action} {RuleId}; yapılandırma sürümü {ConfigVersion}",
            action, rule.RuleId, version);
        await audit.WriteAsync(action, $"rule:{rule.RuleId}", new { configVersion = version, rule = ToDto(rule) }, ct);
        publisher.RequestAll();
    }

    internal static RuleDto ToDto(AlarmRule r) => new(
        r.RuleId, r.Metric, r.Op, r.Threshold, r.ForSeconds, r.CooldownSeconds, r.Severity,
        r.Actions.Select(RuleActionDto.From).ToList(), r.Enabled, r.UpdatedAt);
}
