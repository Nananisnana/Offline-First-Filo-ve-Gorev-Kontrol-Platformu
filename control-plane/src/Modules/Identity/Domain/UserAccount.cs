using FleetControl.Contracts.Identity;

namespace FleetControl.Modules.Identity.Domain;

/// <summary>Kullanıcı hesabı: yalnız e-posta, parola özeti ve rol (kişisel veri tutulmaz).</summary>
internal sealed class UserAccount
{
    public Guid UserId { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string Role { get; private set; } = string.Empty;

    private UserAccount() { }

    public static UserAccount Create(Guid userId, string email, string role)
    {
        if (!Roles.All.Contains(role)) throw new ArgumentException($"Bilinmeyen rol: {role}", nameof(role));
        return new UserAccount { UserId = userId, Email = NormalizeEmail(email), Role = role };
    }

    public void SetPasswordHash(string hash) => PasswordHash = hash;

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
