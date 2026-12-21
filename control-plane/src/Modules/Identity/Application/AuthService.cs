using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Identity.Application;

/// <summary>
/// Giriş (UC-01, FR-01): e-posta + parola → JWT. Parola ASP.NET Core'un <see cref="IPasswordHasher{TUser}"/>'ı ile
/// (PBKDF2, tuzlu) doğrulanır. Başarılı ve başarısız her deneme denetim kaydına yazılır (NFR-3). Kullanıcı yoksa da
/// aynı maliyette bir doğrulama yapılır: yanıt süresinden e-postanın kayıtlı olup olmadığı anlaşılmasın.
/// </summary>
internal sealed class AuthService(
    IUserRepository users,
    IPasswordHasher<UserAccount> hasher,
    ITokenIssuer tokens,
    IAuditWriter audit,
    ILogger<AuthService> logger) : IAuthService
{
    private static readonly UserAccount Dummy = UserAccount.Create(Guid.Empty, "nobody@fleet.local", Roles.Viewer);
    private static readonly string DummyHash = new PasswordHasher<UserAccount>().HashPassword(Dummy, Guid.NewGuid().ToString());

    public async Task<LoginResponse?> LoginAsync(string email, string password, CancellationToken ct)
    {
        var normalized = UserAccount.NormalizeEmail(email);
        var user = await users.FindByEmailAsync(normalized, ct);
        var result = user is null
            ? hasher.VerifyHashedPassword(Dummy, DummyHash, password)
            : hasher.VerifyHashedPassword(user, user.PasswordHash, password);

        if (user is null || result == PasswordVerificationResult.Failed)
        {
            logger.LogWarning("Başarısız giriş denemesi: {Email}", normalized);
            await audit.WriteAsAsync(normalized, "auth.login_failed", $"user:{normalized}", null, ct);
            return null;
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.SetPasswordHash(hasher.HashPassword(user, password));
            await users.SaveChangesAsync(ct);
        }

        var token = tokens.Issue(user);
        await audit.WriteAsAsync(user.Email, "auth.login", $"user:{user.Email}", new { user.Role }, ct);
        return new LoginResponse(token.Token, user.Email, user.Role, token.ExpiresAt);
    }
}
