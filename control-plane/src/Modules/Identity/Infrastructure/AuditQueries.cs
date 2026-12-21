using System.Text.Json;
using FleetControl.Modules.Identity.Application;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>Denetim kaydı okuma (UC-13): en yeniden eskiye, isteğe bağlı eylem/aktör süzgeci ve imleç.</summary>
internal sealed class AuditQueries(NpgsqlDataSource dataSource) : IAuditQueries
{
    public async Task<IReadOnlyList<AuditEntryDto>> ListAsync(
        int limit, string? action, string? actor, long? beforeId, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT id, at, actor, action, target, payload::text, correlation_id
            FROM identity.audit_entries
            WHERE ($1::text IS NULL OR action = $1)
              AND ($2::text IS NULL OR actor = $2)
              AND ($3::bigint IS NULL OR id < $3)
            ORDER BY id DESC
            LIMIT $4
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)action ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)actor ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)beforeId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.AddWithValue(limit);

        var entries = new List<AuditEntryDto>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            JsonElement? payload = reader.IsDBNull(5) ? null : JsonDocument.Parse(reader.GetString(5)).RootElement.Clone();
            entries.Add(new AuditEntryDto(
                reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), payload, reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return entries;
    }
}
