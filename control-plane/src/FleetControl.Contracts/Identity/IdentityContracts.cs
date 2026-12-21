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
    Task WriteAsync(string action, string target, object? payload, CancellationToken ct);
}

public static class Roles
{
    public const string Viewer = "viewer";
    public const string Operator = "operator";
    public const string Admin = "admin";
}
