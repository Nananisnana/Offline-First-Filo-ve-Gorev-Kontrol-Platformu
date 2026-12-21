using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>
/// Okuma modeli projeksiyonu: olay eklendiği işlemin içinde alarmı akışın tamamından yeniden kurar ve
/// <c>alarms.alarms</c> satırını günceller. <c>received_at</c>, <c>AlarmRaised</c> olayının kayda girdiği an
/// (<c>recorded_at</c>): okuma modeli baştan kurulsa ya da olay senkronla başka veritabanına taşınsa da aynı kalır.
/// </summary>
internal sealed class AlarmProjector(ILogger<AlarmProjector> logger) : IStreamProjector
{
    public async Task ProjectAsync(ProjectionContext ctx, CancellationToken ct)
    {
        var alarm = Alarm.Rehydrate(ctx.StreamId, ctx.Stream.Select(AlarmEventTypes.Registry.Deserialize));
        if (!alarm.Exists)
        {
            logger.LogWarning("Oluşma olayı olmayan alarm akışı: {AlarmId}", ctx.StreamId);
            return;
        }

        var receivedAt = ctx.Stream.First(e => e.EventType == nameof(AlarmRaised)).RecordedAt;

        await using var cmd = new NpgsqlCommand("""
            INSERT INTO alarms.alarms (alarm_id, vehicle_id, rule_id, severity, metric, op, value, threshold, actions,
                                       state, raised_at, received_at, acknowledged_by, acknowledged_at, cleared_at,
                                       clear_reason, version)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17)
            ON CONFLICT (alarm_id) DO UPDATE SET
              state = excluded.state, acknowledged_by = excluded.acknowledged_by,
              acknowledged_at = excluded.acknowledged_at, cleared_at = excluded.cleared_at,
              clear_reason = excluded.clear_reason, version = excluded.version
            """, ctx.Connection, ctx.Transaction);
        cmd.Parameters.AddWithValue(alarm.Id);
        cmd.Parameters.AddWithValue(alarm.VehicleId);
        cmd.Parameters.AddWithValue(alarm.RuleId);
        cmd.Parameters.AddWithValue(alarm.Severity);
        cmd.Parameters.AddWithValue(alarm.Metric);
        cmd.Parameters.AddWithValue(alarm.Op);
        cmd.Parameters.AddWithValue(alarm.Value);
        cmd.Parameters.AddWithValue(alarm.Threshold);
        cmd.Parameters.AddWithValue(alarm.Actions.ToArray());
        cmd.Parameters.AddWithValue(alarm.Status.ToWire());
        cmd.Parameters.AddWithValue(alarm.RaisedAt.ToUniversalTime());
        cmd.Parameters.AddWithValue(receivedAt.ToUniversalTime());
        cmd.Parameters.Add(Nullable(alarm.AcknowledgedBy, NpgsqlDbType.Text));
        cmd.Parameters.Add(Nullable(alarm.AcknowledgedAt?.ToUniversalTime(), NpgsqlDbType.TimestampTz));
        cmd.Parameters.Add(Nullable(alarm.ClearedAt?.ToUniversalTime(), NpgsqlDbType.TimestampTz));
        cmd.Parameters.Add(Nullable(alarm.ClearReason, NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(alarm.Version);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlParameter Nullable(object? value, NpgsqlDbType type) =>
        new() { Value = value ?? DBNull.Value, NpgsqlDbType = type };
}
