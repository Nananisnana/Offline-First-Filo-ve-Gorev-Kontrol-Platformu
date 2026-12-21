using System.Text.Json;
using FleetControl.Contracts.Identity;
using FleetControl.SharedKernel.Diagnostics;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>Denetim kaydı: kim, ne zaman, neyi değiştirdi. Aktör isteğin kullanıcısıdır; yoksa <c>anonymous</c>.</summary>
internal sealed class PostgresAuditWriter(NpgsqlDataSource dataSource, ICurrentUser user, ICorrelationContext correlation)
    : IAuditWriter
{
    public const string Anonymous = "anonymous";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task WriteAsync(string action, string target, object? payload, CancellationToken ct) =>
        WriteAsAsync(user.Email ?? Anonymous, action, target, payload, ct);

    public async Task WriteAsAsync(string actor, string action, string target, object? payload, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO identity.audit_entries (actor, action, target, payload, correlation_id)
            VALUES ($1, $2, $3, $4, $5)
            """);
        cmd.Parameters.AddWithValue(actor);
        cmd.Parameters.AddWithValue(action);
        cmd.Parameters.AddWithValue(target);
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = payload is null ? DBNull.Value : JsonSerializer.Serialize(payload, Json),
            NpgsqlDbType = NpgsqlDbType.Jsonb,
        });
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = (object?)correlation.CorrelationId ?? DBNull.Value,
            NpgsqlDbType = NpgsqlDbType.Text,
        });
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
