using FleetControl.Modules.Alarms.Domain;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>Kural eylemi: <c>{"type":"raise_alarm"}</c> ya da <c>{"type":"safe_action","action":"surface"}</c>.</summary>
public sealed record RuleActionDto(string Type, string? Action = null)
{
    internal RuleAction ToDomain() => new(Type, Action);

    internal static RuleActionDto From(RuleAction a) => new(a.Type, a.Action);
}

public sealed record RuleDto(
    string Id,
    string Metric,
    string Op,
    double Threshold,
    int ForSeconds,
    int CooldownSeconds,
    string Severity,
    IReadOnlyList<RuleActionDto> Actions,
    bool Enabled,
    DateTimeOffset UpdatedAt);

/// <summary><c>GET /api/rules</c>: kurallar ve araçlara yayınlanan kural kümesinin sürümü.</summary>
public sealed record RulesDto(int ConfigVersion, IReadOnlyList<RuleDto> Rules);

/// <summary>Kural değişikliğinin sonucu: kural (silmede yok) ve artan yapılandırma sürümü.</summary>
public sealed record RuleChangeDto(RuleDto? Rule, int ConfigVersion);

/// <summary>
/// Oluşturma/güncelleme gövdesi. Alanlar boş bırakılabilir ki eksik alan model bağlama hatası değil,
/// alan adıyla doğrulama hatası (400) olsun. Varsayılanlar: <c>forSeconds=0</c>, <c>cooldownSeconds=60</c>,
/// <c>severity=warning</c>, <c>actions=[raise_alarm]</c>, <c>enabled=true</c>. Güncellemede <see cref="Id"/> yok sayılır.
/// </summary>
public sealed record RuleRequest(
    string? Id,
    string? Metric,
    string? Op,
    double? Threshold,
    int? ForSeconds = null,
    int? CooldownSeconds = null,
    string? Severity = null,
    IReadOnlyList<RuleActionDto>? Actions = null,
    bool? Enabled = null)
{
    public const int DefaultCooldownSeconds = 60;
    public const string DefaultSeverity = "warning";

    internal RuleSpec ToSpec() => new(
        Metric!,
        Op!,
        Threshold!.Value,
        ForSeconds ?? 0,
        CooldownSeconds ?? DefaultCooldownSeconds,
        Severity ?? DefaultSeverity,
        Actions is { Count: > 0 } actions
            ? actions.Select(a => a.ToDomain()).ToList()
            : [new RuleAction(RuleVocabulary.RaiseAlarm)],
        Enabled ?? true);
}

public interface IRuleService
{
    Task<RulesDto> ListAsync(CancellationToken ct);
    Task<RuleDto?> GetAsync(string ruleId, CancellationToken ct);
    Task<RuleChangeDto> CreateAsync(RuleRequest request, CancellationToken ct);
    Task<RuleChangeDto> UpdateAsync(string ruleId, RuleRequest request, CancellationToken ct);
    Task<RuleChangeDto> DeleteAsync(string ruleId, CancellationToken ct);
}

internal interface IRuleRepository
{
    Task<IReadOnlyList<AlarmRule>> ListAsync(CancellationToken ct);
    Task<AlarmRule?> FindAsync(string ruleId, CancellationToken ct);
    Task<int> GetConfigVersionAsync(CancellationToken ct);
    void Add(AlarmRule rule);
    void Remove(AlarmRule rule);

    /// <summary>Değişiklikleri kaydeder ve yapılandırma sürümünü aynı işlemde bir artırır; yeni sürümü döner.</summary>
    Task<int> SaveAndBumpVersionAsync(CancellationToken ct);
}

/// <summary>Kural kümesinin araçlara (yeniden) yayınlanması isteği. Yayın arka planda yapılır.</summary>
public interface IConfigPublishQueue
{
    void RequestAll();
    void Request(string vehicleId);
}

internal sealed class RuleNotFoundException(string ruleId) : Exception($"Kural bulunamadı: {ruleId}");

internal sealed class RuleAlreadyExistsException(string ruleId) : Exception($"Bu kimlikte bir kural zaten var: {ruleId}");
