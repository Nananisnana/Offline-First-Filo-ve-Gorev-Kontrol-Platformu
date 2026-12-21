using FleetControl.Modules.Alarms.Domain;
using FluentValidation;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// Kural doğrulaması (ADR-09: "sunucu doğrular"). Araç yalnız bu sözlükteki kuralları anlar; geçersiz bir kural
/// araca hiç gitmez. Hata → 400 ve alan adıyla hata listesi.
/// </summary>
internal sealed class RuleRequestValidator : AbstractValidator<RuleRequest>
{
    public const string IdPattern = "^[a-z0-9][a-z0-9_-]*$";

    public RuleRequestValidator(bool requireId)
    {
        RuleLevelCascadeMode = CascadeMode.Stop; // alan başına ilk hata yeter (boş alan için "bilinmeyen" denmesin)
        if (requireId)
        {
            RuleFor(r => r.Id)
                .NotEmpty()
                .MaximumLength(RuleVocabulary.MaxRuleIdLength)
                .Matches(IdPattern).WithMessage("Kimlik küçük harf, rakam, '-' ve '_' içerebilir (ör. low-battery)");
        }

        RuleFor(r => r.Metric).NotEmpty().Must(m => RuleVocabulary.Metrics.Contains(m!))
            .WithMessage(r => $"Bilinmeyen metrik: {r.Metric}. Geçerli: {string.Join(", ", RuleVocabulary.Metrics)}");
        RuleFor(r => r.Op).NotEmpty().Must(o => RuleVocabulary.Operators.Contains(o!))
            .WithMessage(r => $"Bilinmeyen işleç: {r.Op}. Geçerli: {string.Join(" ", RuleVocabulary.Operators)}");
        RuleFor(r => r.Threshold).NotNull().Must(t => t is null || double.IsFinite(t.Value))
            .WithMessage("Eşik sonlu bir sayı olmalı");
        RuleFor(r => r.ForSeconds).InclusiveBetween(0, RuleVocabulary.MaxSeconds).When(r => r.ForSeconds is not null);
        RuleFor(r => r.CooldownSeconds).InclusiveBetween(0, RuleVocabulary.MaxSeconds)
            .When(r => r.CooldownSeconds is not null);
        RuleFor(r => r.Severity).Must(s => RuleVocabulary.Severities.Contains(s!)).When(r => r.Severity is not null)
            .WithMessage(r => $"Bilinmeyen önem: {r.Severity}. Geçerli: {string.Join(", ", RuleVocabulary.Severities)}");

        When(r => r.Actions is not null, () =>
        {
            RuleFor(r => r.Actions!).NotEmpty().WithMessage("En az bir eylem gerekli")
                .Must(a => a.Distinct().Count() == a.Count).WithMessage("Aynı eylem iki kez verilmiş");
            RuleForEach(r => r.Actions!).ChildRules(action =>
            {
                action.RuleFor(a => a.Type).Must(t => RuleVocabulary.ActionTypes.Contains(t))
                    .WithMessage(a => $"Bilinmeyen eylem: {a.Type}");
                action.RuleFor(a => a.Action).Must(x => RuleVocabulary.SafeActions.Contains(x!))
                    .When(a => a.Type == RuleVocabulary.SafeAction)
                    .WithMessage(a => $"safe_action için action stop ya da surface olmalı (verilen: {a.Action ?? "yok"})");
                action.RuleFor(a => a.Action).Null().When(a => a.Type == RuleVocabulary.RaiseAlarm)
                    .WithMessage("raise_alarm eylemi action almaz");
            });
        });
    }
}
