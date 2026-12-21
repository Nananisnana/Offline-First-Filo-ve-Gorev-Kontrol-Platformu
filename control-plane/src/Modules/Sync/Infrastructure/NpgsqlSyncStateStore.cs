using FleetControl.Contracts.Sync;
using FleetControl.Modules.Sync.Application;
using Npgsql;

namespace FleetControl.Modules.Sync.Infrastructure;

/// <summary><see cref="ISyncStateStore"/>'un ham Npgsql gerçeklemesi (iki küçük tablo, tek satırlık upsert'ler).</summary>
internal sealed class NpgsqlSyncStateStore(NpgsqlDataSource dataSource) : ISyncStateStore
{
    private const int MaxErrorLength = 500;

    public async Task<IReadOnlyDictionary<string, SyncCursor>> GetCursorsAsync(CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT stream, last_seq, last_success_at, last_error, last_error_at FROM sync.cursors");
        var result = new Dictionary<string, SyncCursor>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var cursor = new SyncCursor(
                reader.GetString(0), reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4));
            result[cursor.Stream] = cursor;
        }

        return result;
    }

    public async Task SaveSuccessAsync(string stream, long lastSeq, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO sync.cursors (stream, last_seq, last_success_at, updated_at) VALUES ($1, $2, now(), now())
            ON CONFLICT (stream) DO UPDATE SET last_seq = excluded.last_seq, last_success_at = now(),
              last_error = NULL, last_error_at = NULL, updated_at = now()
            """);
        cmd.Parameters.AddWithValue(stream);
        cmd.Parameters.AddWithValue(lastSeq);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveErrorAsync(string stream, string error, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO sync.cursors (stream, last_error, last_error_at, updated_at) VALUES ($1, $2, now(), now())
            ON CONFLICT (stream) DO UPDATE SET last_error = excluded.last_error, last_error_at = now(), updated_at = now()
            """);
        cmd.Parameters.AddWithValue(stream);
        cmd.Parameters.AddWithValue(error.Length > MaxErrorLength ? error[..MaxErrorLength] : error);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecordInboundAsync(string stream, string instanceId, long toSeq, SyncResult result, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO sync.inbound AS i (stream, instance_id, last_to_seq, last_received_at, batches, total_accepted, total_duplicates)
            VALUES ($1, $2, $3, now(), 1, $4, $5)
            ON CONFLICT (stream, instance_id) DO UPDATE SET
              last_to_seq = excluded.last_to_seq, last_received_at = now(), batches = i.batches + 1,
              total_accepted = i.total_accepted + excluded.total_accepted,
              total_duplicates = i.total_duplicates + excluded.total_duplicates
            """);
        cmd.Parameters.AddWithValue(stream);
        cmd.Parameters.AddWithValue(instanceId);
        cmd.Parameters.AddWithValue(toSeq);
        cmd.Parameters.AddWithValue((long)result.Accepted);
        cmd.Parameters.AddWithValue((long)result.Duplicates);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<SyncInbound>> GetInboundAsync(CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT stream, instance_id, last_to_seq, last_received_at, batches, total_accepted, total_duplicates
            FROM sync.inbound ORDER BY instance_id, stream
            """);
        var result = new List<SyncInbound>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new SyncInbound(reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)));
        }

        return result;
    }
}
