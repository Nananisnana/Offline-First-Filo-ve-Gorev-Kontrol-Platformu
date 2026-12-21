namespace FleetControl.Contracts.Identity;

/// <summary>İsteği yapan kullanıcı. Controller'lar ve denetim kaydı kullanır.</summary>
public interface ICurrentUser
{
    string? UserId { get; }
    string? Email { get; }
    string? Role { get; }
}

/// <summary>Her değişiklik işleminin denetim kaydına yazılması (FR-15).</summary>
public interface IAuditWriter
{
    /// <summary>Aktör isteği yapan kullanıcıdır (<see cref="ICurrentUser.Email"/>; yoksa <c>anonymous</c>).</summary>
    Task WriteAsync(string action, string target, object? payload, CancellationToken ct);

    /// <summary>Aktörü açıkça verilen kayıt (ör. giriş denemesinde henüz kimlik yokken denenen e-posta).</summary>
    Task WriteAsAsync(string actor, string action, string target, object? payload, CancellationToken ct);
}

/// <summary>Üç sabit rol (ADR-11): operatör izleyicinin, yönetici operatörün yaptığı her şeyi yapar.</summary>
public static class Roles
{
    public const string Viewer = "viewer";
    public const string Operator = "operator";
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Viewer, Operator, Admin];
}

/// <summary>
/// Yetki politikaları (plan 6.2 yetkilendirme tablosu). Controller'lar <c>[Authorize(Policy = ...)]</c> ile kullanır;
/// politikaların tanımı Identity modülündedir.
/// </summary>
public static class Policies
{
    /// <summary>Giriş yapmış ve rolü olan herkes: bütün okuma uçları (varsayılan politika).</summary>
    public const string Viewer = "viewer";

    /// <summary>operator ya da admin: görev, kural, komut, alarm onayı.</summary>
    public const string Operator = "operator";

    /// <summary>Yalnız admin: denetim kaydı.</summary>
    public const string Admin = "admin";
}
