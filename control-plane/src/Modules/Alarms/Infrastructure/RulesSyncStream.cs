using System.Text.Json;
using FleetControl.Contracts.Sync;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>
/// Kural kümesinin senkron akışı (ADR-07): <b>anlık görüntü</b>, sürümü <c>alarms.config_state.config_version</c>.
/// Kural değişikliği sürümü aynı işlemde artırdığı için sürüm değişmediyse küme de değişmemiştir.
/// Alıcı sürüm farklıysa bulutun kural tablosunu tek işlemde gelen kümeyle değiştirir (bulut kural yazamaz,
/// yazan tek örnek sahadır). Bu akış Sync modülüne dokunmadan eklendi: yeni akış = yeni kaynak + alıcı (OCP).
/// </summary>
internal sealed class RulesSyncStream(NpgsqlDataSource dataSource) : ISyncSource, ISyncSink
{
    public const string Name = "rules";

    private sealed record RuleItem(
        string RuleId, string Metric, string Op, double Threshold, int ForSeconds, int CooldownSeconds, string Severity,
        JsonElement Actions, bool Enabled, DateTimeOffset UpdatedAt);

    private sealed record Snapshot(int ConfigVersion, RuleItem[] Rules);

    public string Stream => Name;

    public async Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct)
    {
        var snapshot = await ReadSnapshotAsync(ct);
        return snapshot.ConfigVersion == request.AfterSeq
            ? SyncBatch.Empty(Name, request.AfterSeq)
            : new SyncBatch(Name, request.AfterSeq, snapshot.ConfigVersion,
                [JsonSerializer.SerializeToElement(snapshot, JsonSerializerOptions.Web)]);
    }

    public async Task<long> PendingAsync(long afterSeq, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("SELECT config_version FROM alarms.config_state WHERE id = 1");
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) == afterSeq ? 0 : 1;
    }

    public async Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct)
    {
        if (batch.Items.Count != 1)
            throw new SyncPayloadException("Kural akışı tek bir anlık görüntü bekler");
        var snapshot = Parse(batch.Items[0]);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var check = new NpgsqlCommand(
                         "SELECT config_version FROM alarms.config_state WHERE id = 1 FOR UPDATE", conn, tx))
        {
            if (Convert.ToInt32(await check.ExecuteScalarAsync(ct)) == snapshot.ConfigVersion)
                return new SyncResult(0, 1);
        }

        await Exec(conn, tx, "DELETE FROM alarms.rules", ct);
        foreach (var r in snapshot.Rules)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO alarms.rules (rule_id, metric, op, threshold, for_seconds, cooldown_seconds, severity,
                                          actions, enabled, updated_at)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
                """, conn, tx);
            cmd.Parameters.AddWithValue(r.RuleId);
            cmd.Parameters.AddWithValue(r.Metric);
            cmd.Parameters.AddWithValue(r.Op);
            cmd.Parameters.AddWithValue(r.Threshold);
            cmd.Parameters.AddWithValue(r.ForSeconds);
            cmd.Parameters.AddWithValue(r.CooldownSeconds);
            cmd.Parameters.AddWithValue(r.Severity);
            cmd.Parameters.Add(new NpgsqlParameter { Value = r.Actions.GetRawText(), NpgsqlDbType = NpgsqlDbType.Jsonb });
            cmd.Parameters.AddWithValue(r.Enabled);
            cmd.Parameters.AddWithValue(r.UpdatedAt.ToUniversalTime());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await using (var version = new NpgsqlCommand(
                         "UPDATE alarms.config_state SET config_version = $1 WHERE id = 1", conn, tx))
        {
            version.Parameters.AddWithValue(snapshot.ConfigVersion);
            await version.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new SyncResult(1, 0);
    }

    private async Task<Snapshot> ReadSnapshotAsync(CancellationToken ct)
    {
        // Sürüm ile küme aynı anlık görüntüden okunur (tek ifade, tek MVCC anlık görüntüsü)
        await using var cmd = dataSource.CreateCommand("""
            SELECT s.config_version, r.rule_id, r.metric, r.op, r.threshold, r.for_seconds, r.cooldown_seconds,
                   r.severity, r.actions::text, r.enabled, r.updated_at
            FROM alarms.config_state s LEFT JOIN alarms.rules r ON true
            WHERE s.id = 1 ORDER BY r.rule_id
            """);
        var version = 0;
        var rules = new List<RuleItem>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            version = reader.GetInt32(0);
            if (reader.IsDBNull(1)) continue;
            using var actions = JsonDocument.Parse(reader.GetString(8));
            rules.Add(new RuleItem(
                reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetDouble(4), reader.GetInt32(5),
                reader.GetInt32(6), reader.GetString(7), actions.RootElement.Clone(), reader.GetBoolean(9),
                reader.GetFieldValue<DateTimeOffset>(10)));
        }

        return new Snapshot(version, [.. rules]);
    }

    private static Snapshot Parse(JsonElement json)
    {
        Snapshot? snapshot;
        try
        {
            snapshot = json.Deserialize<Snapshot>(JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            throw new SyncPayloadException($"Kural kümesi çözülemedi: {ex.Message}", ex);
        }

        if (snapshot is null || snapshot.ConfigVersion <= 0 || snapshot.Rules is null
            || snapshot.Rules.Any(r => string.IsNullOrEmpty(r.RuleId) || r.Actions.ValueKind != JsonValueKind.Array))
            throw new SyncPayloadException("Kural kümesinde configVersion ve her kural için ruleId ile actions zorunlu");
        return snapshot;
    }

    private static async Task Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
