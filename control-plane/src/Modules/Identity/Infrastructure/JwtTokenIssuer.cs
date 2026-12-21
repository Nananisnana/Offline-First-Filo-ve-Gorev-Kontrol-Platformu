using System.Security.Claims;
using System.Text;
using FleetControl.Modules.Identity.Application;
using FleetControl.Modules.Identity.Domain;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary><c>Jwt__*</c> ayarları. Gizli anahtar koda gömülmez; <c>.env</c>'den gelir ve en az 32 karakterdir.</summary>
internal sealed class JwtOptions
{
    public const string Section = "Jwt";
    public const int MinSecretLength = 32;

    public string Secret { get; set; } = string.Empty;
    public string Issuer { get; set; } = "fleet-control";
    public string Audience { get; set; } = "fleet-panel";
    public int LifetimeMinutes { get; set; } = 480;

    public SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(Secret));
}

/// <summary>Kısa ömürlü (varsayılan 8 saat) HS256 imzalı jeton: <c>sub</c>, <c>email</c>, <c>role</c>.</summary>
internal sealed class JwtTokenIssuer(IOptions<JwtOptions> options, IClock clock) : ITokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();

    public IssuedToken Issue(UserAccount user)
    {
        var o = options.Value;
        var now = clock.UtcNow;
        var expires = now.AddMinutes(o.LifetimeMinutes);
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(IdentityClaims.Role, user.Role),
            ]),
            SigningCredentials = new SigningCredentials(o.SigningKey(), SecurityAlgorithms.HmacSha256),
        });
        return new IssuedToken(token, expires);
    }
}

internal static class IdentityClaims
{
    public const string Role = "role";
    public const string Email = "email";
}
