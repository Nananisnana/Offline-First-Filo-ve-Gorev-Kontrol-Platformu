namespace FleetControl.Modules.Alarms.Domain;

/// <summary>Kuralın eylemi: alarm üret ya da güvenli eylem (dur / yüzeye çık) uygula.</summary>
internal sealed record RuleAction(string Type, string? Action = null);

/// <summary>
/// Bildirimsel eşik kuralı: <c>metric op threshold</c>, <see cref="ForSeconds"/> boyunca doğruysa tetiklenir,
/// son tetiklemeden <see cref="CooldownSeconds"/> geçmeden yeniden tetiklenmez (ADR-09).
/// Kural sunucuda yalnız saklanır ve doğrulanır; değerlendirmeyi araç yapar (FR-10).
/// </summary>
internal sealed class AlarmRule
{
    public string RuleId { get; private set; } = string.Empty;
    public string Metric { get; private set; } = string.Empty;
    public string Op { get; private set; } = string.Empty;
    public double Threshold { get; private set; }
    public int ForSeconds { get; private set; }
    public int CooldownSeconds { get; private set; }
    public string Severity { get; private set; } = string.Empty;
    public IReadOnlyList<RuleAction> Actions { get; private set; } = [];
    public bool Enabled { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private AlarmRule() { }

    public static AlarmRule Create(string ruleId, RuleSpec spec, DateTimeOffset at)
    {
        var rule = new AlarmRule { RuleId = ruleId };
        rule.Update(spec, at);
        return rule;
    }

    public void Update(RuleSpec spec, DateTimeOffset at)
    {
        Metric = spec.Metric;
        Op = spec.Op;
        Threshold = spec.Threshold;
        ForSeconds = spec.ForSeconds;
        CooldownSeconds = spec.CooldownSeconds;
        Severity = spec.Severity;
        Actions = [.. spec.Actions];
        Enabled = spec.Enabled;
        UpdatedAt = at;
    }
}

/// <summary>Kuralın kimlik dışındaki tanımı (doğrulanmış).</summary>
internal sealed record RuleSpec(
    string Metric,
    string Op,
    double Threshold,
    int ForSeconds,
    int CooldownSeconds,
    string Severity,
    IReadOnlyList<RuleAction> Actions,
    bool Enabled);
