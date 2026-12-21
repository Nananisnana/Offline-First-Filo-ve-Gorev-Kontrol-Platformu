using FleetControl.Modules.Alarms.Domain;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>
/// <c>fleet/{vehicleId}/config</c> (retained) mesajı (plan 6.4). Şeması ajandaki <c>ConfigMessage</c>'tan üretilir
/// (<c>docs/schemas/config.schema.json</c>); sözleşme testi bu kaydın çıktısını şemaya karşı doğrular.
/// <see cref="SampleIntervalS"/> boşsa araç kendi örnekleme aralığını korur.
/// </summary>
public sealed record ConfigMessage(int V, int ConfigVersion, IReadOnlyList<ConfigRule> Rules, double? SampleIntervalS = null)
{
    public const int SchemaVersion = 1;

    /// <summary>Yalnız etkin kurallar araca gider; devre dışı kural araçta hiç yoktur.</summary>
    internal static ConfigMessage From(int configVersion, IEnumerable<AlarmRule> rules) => new(
        SchemaVersion,
        configVersion,
        rules.Where(r => r.Enabled)
            .OrderBy(r => r.RuleId, StringComparer.Ordinal)
            .Select(r => new ConfigRule(r.RuleId, r.Metric, r.Op, r.Threshold, r.ForSeconds, r.CooldownSeconds, r.Severity,
                r.Actions.Select(RuleActionDto.From).ToList()))
            .ToList());
}

public sealed record ConfigRule(
    string Id,
    string Metric,
    string Op,
    double Threshold,
    int ForSeconds,
    int CooldownSeconds,
    string Severity,
    IReadOnlyList<RuleActionDto> Actions);
