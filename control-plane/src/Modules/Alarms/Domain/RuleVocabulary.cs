namespace FleetControl.Modules.Alarms.Domain;

/// <summary>
/// Kural dilinin sözcükleri (ADR-09). Ajandaki pydantic modeliyle (<c>models.Rule</c>) aynı olmalı;
/// uyum <c>MessageSchemaTests</c>'te üretilen <c>config</c> mesajı şemaya karşı doğrulanarak denetlenir (TD-08).
/// </summary>
internal static class RuleVocabulary
{
    public static readonly IReadOnlyList<string> Metrics =
        ["battery_pct", "depth_m", "heading_deg", "speed_mps", "pos_x", "pos_y", "temp_c"];

    public static readonly IReadOnlyList<string> Operators = ["<", "<=", ">", ">=", "=="];

    public static readonly IReadOnlyList<string> Severities = ["info", "warning", "critical"];

    public const string RaiseAlarm = "raise_alarm";
    public const string SafeAction = "safe_action";

    public static readonly IReadOnlyList<string> ActionTypes = [RaiseAlarm, SafeAction];

    public static readonly IReadOnlyList<string> SafeActions = ["stop", "surface"];

    /// <summary>Bir günden uzun süre ya da bekleme anlamsız: araç yeniden başlayınca zaten sıfırlanır.</summary>
    public const int MaxSeconds = 86_400;

    public const int MaxRuleIdLength = 64;
}
