using System.Text.Json;
using FleetControl.Contracts.Sync;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>
/// <c>telemetry.samples</c> senkron akışı (ADR-07). İmleç <c>ingest_seq</c> (sahadaki kimlik sütunu); bulut kendi
/// <c>ingest_seq</c> değerini verir ama <c>received_at</c> sahadakiyle aynı kalır (yakınsama ölçümü buna dayanır).
/// Alıcı <c>(vehicle_id, seq)</c> birincil anahtarıyla yinelemeleri atlar. Toplu ve satır düzeyinde çalıştığı için
/// ham Npgsql kullanır (<see cref="NpgsqlTelemetryStore"/> ile aynı gerekçe).
/// </summary>
internal sealed class TelemetrySyncStream(NpgsqlDataSource dataSource) : ISyncSource, ISyncSink
{
    public const string Name = "telemetry";

    private sealed record Item(
        string VehicleId, long Seq, DateTimeOffset Time, DateTimeOffset ReceivedAt,
        float? BatteryPct, float? DepthM, float? HeadingDeg, float? SpeedMps, float? PosX, float? PosY, float? TempC);

    // Aday pencere içinde kararlılık penceresine düşen ilk satırda kesilir (bkz. SyncReadRequest.SettleSeconds).
    private const string ReadSql = """
        WITH c AS (
          SELECT ingest_seq, vehicle_id, seq, time, received_at,
                 battery_pct, depth_m, heading_deg, speed_mps, pos_x, pos_y, temp_c
          FROM telemetry.samples WHERE ingest_seq > $1 ORDER BY ingest_seq LIMIT $2)
        SELECT * FROM c
        WHERE ingest_seq < coalesce(
          (SELECT min(ingest_seq) FROM c WHERE received_at >= now() - make_interval(secs => $3)),
          9223372036854775807)
        ORDER BY ingest_seq
        """;

    private const string InsertSql = """
        INSERT INTO telemetry.samples
          (vehicle_id, seq, time, received_at, battery_pct, depth_m, heading_deg, speed_mps, pos_x, pos_y, temp_c)
        SELECT * FROM unnest(@v, @s, @t, @r, @b, @d, @h, @sp, @x, @y, @tc)
        ON CONFLICT (vehicle_id, seq) DO NOTHING
        """;

    public string Stream => Name;

    public async Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand(ReadSql);
        cmd.Parameters.AddWithValue(request.AfterSeq);
        cmd.Parameters.AddWithValue(request.Max);
        cmd.Parameters.AddWithValue(request.SettleSeconds);

        var items = new List<JsonElement>();
        var last = request.AfterSeq;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            last = reader.GetInt64(0);
            items.Add(JsonSerializer.SerializeToElement(new Item(
                reader.GetString(1), reader.GetInt64(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4),
                Real(reader, 5), Real(reader, 6), Real(reader, 7), Real(reader, 8), Real(reader, 9), Real(reader, 10),
                Real(reader, 11)), JsonSerializerOptions.Web));
        }

        return items.Count == 0 ? SyncBatch.Empty(Name, request.AfterSeq) : new SyncBatch(Name, request.AfterSeq, last, items);
    }

    public async Task<long> PendingAsync(long afterSeq, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("SELECT count(*) FROM telemetry.samples WHERE ingest_seq > $1");
        cmd.Parameters.AddWithValue(afterSeq);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct)
    {
        var rows = batch.Items.Select(Parse).ToList();
        if (rows.Count == 0) return new SyncResult(0, 0);

        await using var cmd = dataSource.CreateCommand(InsertSql);
        cmd.Parameters.Add(new NpgsqlParameter<string[]>("v", NpgsqlDbType.Array | NpgsqlDbType.Text) { TypedValue = [.. rows.Select(r => r.VehicleId)] });
        cmd.Parameters.Add(new NpgsqlParameter<long[]>("s", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { TypedValue = [.. rows.Select(r => r.Seq)] });
        cmd.Parameters.Add(new NpgsqlParameter<DateTime[]>("t", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { TypedValue = [.. rows.Select(r => r.Time.UtcDateTime)] });
        cmd.Parameters.Add(new NpgsqlParameter<DateTime[]>("r", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { TypedValue = [.. rows.Select(r => r.ReceivedAt.UtcDateTime)] });
        Add(cmd, "b", rows, r => r.BatteryPct);
        Add(cmd, "d", rows, r => r.DepthM);
        Add(cmd, "h", rows, r => r.HeadingDeg);
        Add(cmd, "sp", rows, r => r.SpeedMps);
        Add(cmd, "x", rows, r => r.PosX);
        Add(cmd, "y", rows, r => r.PosY);
        Add(cmd, "tc", rows, r => r.TempC);
        var accepted = await cmd.ExecuteNonQueryAsync(ct);
        return new SyncResult(accepted, rows.Count - accepted);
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
            throw new SyncPayloadException($"Telemetri satırı çözülemedi: {ex.Message}", ex);
        }

        if (item is null || string.IsNullOrEmpty(item.VehicleId) || item.Seq <= 0 || item.Time == default || item.ReceivedAt == default)
            throw new SyncPayloadException("Telemetri satırında vehicleId, seq, time ve receivedAt zorunlu");
        return item;
    }

    private static float? Real(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFloat(ordinal);

    private static void Add(NpgsqlCommand cmd, string name, List<Item> rows, Func<Item, float?> pick) =>
        cmd.Parameters.Add(new NpgsqlParameter<float?[]>(name, NpgsqlDbType.Array | NpgsqlDbType.Real) { TypedValue = [.. rows.Select(pick)] });
}
