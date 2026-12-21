using FleetControl.Modules.Telemetry.Application;
using FleetControl.Modules.Telemetry.Domain;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>
/// Ham Npgsql ile toplu yazım (EF Core'un iki bilinçli istisnasından biri): tek bir
/// <c>INSERT ... SELECT unnest(...) ON CONFLICT DO NOTHING</c> ifadesi.
/// </summary>
internal sealed class NpgsqlTelemetryStore(NpgsqlDataSource dataSource) : ITelemetryStore
{
    private const string Sql = """
        INSERT INTO telemetry.samples
          (vehicle_id, seq, time, battery_pct, depth_m, heading_deg, speed_mps, pos_x, pos_y, temp_c)
        SELECT * FROM unnest(@v, @s, @t, @b, @d, @h, @sp, @x, @y, @tc)
        ON CONFLICT (vehicle_id, seq) DO NOTHING
        """;

    public async Task<int> InsertAsync(IReadOnlyList<TelemetryRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return 0;

        await using var cmd = dataSource.CreateCommand(Sql);
        cmd.Parameters.Add(new NpgsqlParameter<string[]>("v", NpgsqlDbType.Array | NpgsqlDbType.Text) { TypedValue = [.. rows.Select(r => r.VehicleId)] });
        cmd.Parameters.Add(new NpgsqlParameter<long[]>("s", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { TypedValue = [.. rows.Select(r => r.Seq)] });
        cmd.Parameters.Add(new NpgsqlParameter<DateTime[]>("t", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz) { TypedValue = [.. rows.Select(r => r.Time.UtcDateTime)] });
        Add(cmd, "b", rows, r => r.BatteryPct);
        Add(cmd, "d", rows, r => r.DepthM);
        Add(cmd, "h", rows, r => r.HeadingDeg);
        Add(cmd, "sp", rows, r => r.SpeedMps);
        Add(cmd, "x", rows, r => r.PosX);
        Add(cmd, "y", rows, r => r.PosY);
        Add(cmd, "tc", rows, r => r.TempC);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void Add(NpgsqlCommand cmd, string name, IReadOnlyList<TelemetryRow> rows, Func<TelemetryRow, float> pick) =>
        cmd.Parameters.Add(new NpgsqlParameter<float[]>(name, NpgsqlDbType.Array | NpgsqlDbType.Real) { TypedValue = [.. rows.Select(pick)] });
}
