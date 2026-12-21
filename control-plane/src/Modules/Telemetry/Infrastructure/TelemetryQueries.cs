using FleetControl.Contracts.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>Contracts'taki <see cref="ITelemetryQueries"/> Facade'ının gerçeklemesi.</summary>
internal sealed class TelemetryQueries(TelemetryDbContext db) : ITelemetryQueries
{
    public const int MaxRawPoints = 20_000;

    public async Task<IReadOnlyList<TelemetryPoint>> WindowAsync(
        string vehicleId, DateTimeOffset from, DateTimeOffset to, TimeSpan? bucket, CancellationToken ct)
    {
        if (bucket is { } b && b > TimeSpan.Zero)
        {
            // date_bin ile seyreltme: kova başına ortalama, kovadaki son seq
            return await db.Database.SqlQuery<TelemetryPoint>($"""
                SELECT date_bin({b}, time, TIMESTAMPTZ '2000-01-01') AS "Time",
                       max(seq) AS "Seq",
                       avg(battery_pct)::float8 AS "BatteryPct", avg(depth_m)::float8 AS "DepthM",
                       avg(heading_deg)::float8 AS "HeadingDeg", avg(speed_mps)::float8 AS "SpeedMps",
                       avg(pos_x)::float8 AS "PosX", avg(pos_y)::float8 AS "PosY", avg(temp_c)::float8 AS "TempC"
                FROM telemetry.samples
                WHERE vehicle_id = {vehicleId} AND time >= {from} AND time <= {to}
                GROUP BY 1 ORDER BY 1
                """).ToListAsync(ct);
        }

        var rows = await db.Samples.AsNoTracking()
            .Where(s => s.VehicleId == vehicleId && s.Time >= from && s.Time <= to)
            .OrderBy(s => s.Time).ThenBy(s => s.Seq)
            .Take(MaxRawPoints)
            .ToListAsync(ct);
        return rows.Select(ToPoint).ToList();
    }

    public async Task<TelemetryPoint?> LatestAsync(string vehicleId, CancellationToken ct)
    {
        var row = await db.Samples.AsNoTracking()
            .Where(s => s.VehicleId == vehicleId)
            .OrderByDescending(s => s.Time)
            .FirstOrDefaultAsync(ct);
        return row is null ? null : ToPoint(row);
    }

    private static TelemetryPoint ToPoint(SampleEntity s) =>
        new(s.Time, s.Seq, s.BatteryPct, s.DepthM, s.HeadingDeg, s.SpeedMps, s.PosX, s.PosY, s.TempC);
}
