using System.Security.Cryptography;
using System.Text.Json;
using FleetControl.Contracts.Sync;
using Npgsql;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary>
/// <c>fleet.vehicles</c> senkron akışı (ADR-07): <b>anlık görüntü</b>. Araç listesi küçüktür ve satırlar yerinde
/// güncellenir (son görülme, bekleyen outbox); bu yüzden her turda listenin tamamı okunur, içeriğin parmak izi
/// <see cref="SyncBatch.ToSeq"/> olur ve parmak izi değişmediyse hiçbir şey gönderilmez.
/// Alıcı satırları üzerine yazar; yalnız gerçekten değişen satırlar "kabul" sayılır.
/// Bulut, aracın sahadaki son bilinen durumunu gösterir (çevrimiçi bilgisi son senkron anındaki haldir).
/// </summary>
internal sealed class VehiclesSyncStream(NpgsqlDataSource dataSource) : ISyncSource, ISyncSink
{
    public const string Name = "vehicles";

    private sealed record Item(
        string VehicleId, string Name, string Adapter, string[] Capabilities, string Status, DateTimeOffset? LastSeenAt,
        long LastSeq, int PendingOutbox, int ConfigVersionApplied, string? AgentVersion, DateTimeOffset UpdatedAt);

    private const string UpsertSql = """
        INSERT INTO fleet.vehicles AS v (vehicle_id, name, adapter, capabilities, status, last_seen_at, last_seq,
                                         pending_outbox, config_version_applied, agent_version, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
        ON CONFLICT (vehicle_id) DO UPDATE SET
          name = excluded.name, adapter = excluded.adapter, capabilities = excluded.capabilities,
          status = excluded.status, last_seen_at = excluded.last_seen_at, last_seq = excluded.last_seq,
          pending_outbox = excluded.pending_outbox, config_version_applied = excluded.config_version_applied,
          agent_version = excluded.agent_version, updated_at = excluded.updated_at
        WHERE (v.name, v.adapter, v.capabilities, v.status, v.last_seen_at, v.last_seq, v.pending_outbox,
               v.config_version_applied, v.agent_version, v.updated_at)
          IS DISTINCT FROM
              (excluded.name, excluded.adapter, excluded.capabilities, excluded.status, excluded.last_seen_at,
               excluded.last_seq, excluded.pending_outbox, excluded.config_version_applied, excluded.agent_version,
               excluded.updated_at)
        """;

    public string Stream => Name;

    public async Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct)
    {
        var (items, fingerprint) = await SnapshotAsync(ct);
        return items.Count == 0 || fingerprint == request.AfterSeq
            ? SyncBatch.Empty(Name, request.AfterSeq)
            : new SyncBatch(Name, request.AfterSeq, fingerprint, items);
    }

    public async Task<long> PendingAsync(long afterSeq, CancellationToken ct)
    {
        var (items, fingerprint) = await SnapshotAsync(ct);
        return fingerprint == afterSeq ? 0 : items.Count;
    }

    public async Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct)
    {
        var rows = batch.Items.Select(Parse).ToList();
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var accepted = 0;
        foreach (var r in rows)
        {
            await using var cmd = new NpgsqlCommand(UpsertSql, conn, tx);
            cmd.Parameters.AddWithValue(r.VehicleId);
            cmd.Parameters.AddWithValue(r.Name);
            cmd.Parameters.AddWithValue(r.Adapter);
            cmd.Parameters.AddWithValue(r.Capabilities);
            cmd.Parameters.AddWithValue(r.Status);
            cmd.Parameters.AddWithValue(r.LastSeenAt?.ToUniversalTime() is { } seen ? seen : DBNull.Value);
            cmd.Parameters.AddWithValue(r.LastSeq);
            cmd.Parameters.AddWithValue(r.PendingOutbox);
            cmd.Parameters.AddWithValue(r.ConfigVersionApplied);
            cmd.Parameters.AddWithValue((object?)r.AgentVersion ?? DBNull.Value);
            cmd.Parameters.AddWithValue(r.UpdatedAt.ToUniversalTime());
            accepted += await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new SyncResult(accepted, rows.Count - accepted);
    }

    private async Task<(List<JsonElement> Items, long Fingerprint)> SnapshotAsync(CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT vehicle_id, name, adapter, capabilities, status, last_seen_at, last_seq, pending_outbox,
                   config_version_applied, agent_version, updated_at
            FROM fleet.vehicles ORDER BY vehicle_id
            """);
        var rows = new List<Item>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new Item(
                    reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<string[]>(3),
                    reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                    reader.GetInt64(6), reader.GetInt32(7), reader.GetInt32(8), reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.GetFieldValue<DateTimeOffset>(10)));
            }
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(rows, JsonSerializerOptions.Web);
        // Parmak izi: içeriğin SHA-256 özetinin ilk 8 baytı (pozitif, sıfırdan farklı: 0 "hiç gönderilmedi" demek)
        var fingerprint = BitConverter.ToInt64(SHA256.HashData(bytes), 0) & long.MaxValue;
        return ([.. rows.Select(r => JsonSerializer.SerializeToElement(r, JsonSerializerOptions.Web))],
            fingerprint == 0 ? 1 : fingerprint);
    }

    private static Item Parse(JsonElement json)
    {
        Item? item;
        try
        {
            item = json.Deserialize<Item>(JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            throw new SyncPayloadException($"Araç satırı çözülemedi: {ex.Message}", ex);
        }

        if (item is null || string.IsNullOrEmpty(item.VehicleId) || string.IsNullOrEmpty(item.Name)
            || string.IsNullOrEmpty(item.Adapter) || item.Capabilities is null
            || item.Status is not ("online" or "offline") || item.UpdatedAt == default)
            throw new SyncPayloadException(
                "Araç satırında vehicleId, name, adapter, capabilities, status (online|offline) ve updatedAt zorunlu");
        return item;
    }
}
