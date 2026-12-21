using FleetControl.Modules.Identity.Domain;

namespace FleetControl.Modules.Identity.Application;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record LoginResponse(string Token, string Email, string Role, DateTimeOffset ExpiresAt);

public sealed record MeDto(string? UserId, string? Email, string? Role);

public sealed record AuditEntryDto(long Id, DateTimeOffset At, string Actor, string Action, string Target,
    System.Text.Json.JsonElement? Payload, string? CorrelationId);

public interface IAuthService
{
    /// <summary>Doğru kimlik bilgisinde jeton; aksi halde <c>null</c> (hangi alanın yanlış olduğu söylenmez).</summary>
    Task<LoginResponse?> LoginAsync(string email, string password, CancellationToken ct);
}

public interface IAuditQueries
{
    Task<IReadOnlyList<AuditEntryDto>> ListAsync(int limit, string? action, string? actor, long? beforeId, CancellationToken ct);
}

internal interface IUserRepository
{
    Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct);
    void Add(UserAccount user);
    Task SaveChangesAsync(CancellationToken ct);
}

internal sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

internal interface ITokenIssuer
{
    IssuedToken Issue(UserAccount user);
}
