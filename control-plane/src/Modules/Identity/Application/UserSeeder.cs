using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Identity.Application;

/// <summary>
/// Üç sabit kullanıcıyı (TD-09) <c>Seed__AdminPassword</c>, <c>Seed__OperatorPassword</c>, <c>Seed__ViewerPassword</c>
/// değerleriyle oluşturur. Parola değişkeni değiştiyse özet güncellenir; boşsa o kullanıcı oluşturulmaz (parola koda
/// gömülmez).
/// </summary>
internal sealed class UserSeeder(
    IUserRepository users, IPasswordHasher<UserAccount> hasher, IConfiguration configuration, ILogger<UserSeeder> logger)
{
    public static readonly IReadOnlyList<(string Email, string Role, string Key)> SeedUsers =
    [
        ("admin@fleet.local", Roles.Admin, "Seed:AdminPassword"),
        ("operator@fleet.local", Roles.Operator, "Seed:OperatorPassword"),
        ("viewer@fleet.local", Roles.Viewer, "Seed:ViewerPassword"),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        foreach (var (email, role, key) in SeedUsers)
        {
            var password = configuration[key];
            if (string.IsNullOrEmpty(password))
            {
                logger.LogWarning("{Key} boş: {Email} kullanıcısı oluşturulmadı", key, email);
                continue;
            }

            var user = await users.FindByEmailAsync(email, ct);
            if (user is null)
            {
                user = UserAccount.Create(Guid.NewGuid(), email, role);
                user.SetPasswordHash(hasher.HashPassword(user, password));
                users.Add(user);
                logger.LogInformation("Tohum kullanıcı oluşturuldu: {Email} ({Role})", email, role);
            }
            else if (hasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
            {
                user.SetPasswordHash(hasher.HashPassword(user, password));
                logger.LogInformation("Tohum kullanıcının parolası güncellendi: {Email}", email);
            }
        }

        await users.SaveChangesAsync(ct);
    }
}
