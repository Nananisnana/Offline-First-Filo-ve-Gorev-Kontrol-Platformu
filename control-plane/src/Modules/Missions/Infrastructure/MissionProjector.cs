using System.Text.Json;
using FleetControl.Modules.Missions.Application;
using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.EventStore;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>
/// Okuma modeli projeksiyonu: olay eklendiği işlemin içinde görevi akışın tamamından yeniden kurar
/// ve <c>missions.missions</c> satırını günceller. Akışın tamamından kurmak, sunucu olayı ile araç
/// olgusu yarışsa bile okuma modelinin kayıtla aynı sonucu vermesini sağlar.
/// </summary>
internal sealed class MissionProjector(EventTypeRegistry registry, ILogger<MissionProjector> logger) : IStreamProjector
{
    public async Task ProjectAsync(ProjectionContext ctx, CancellationToken ct)
    {
        var appended = ctx.Appended.Select(e => e.EventId).ToHashSet();
        var (mission, trace) = Rebuild(registry, ctx.StreamId, ctx.Stream);
        foreach (var (stored, applied) in trace)
        {
            if (applied || !appended.Contains(stored.EventId)) continue;
            logger.LogWarning(
                "Araç olgusu geçersiz geçiş gösteriyor; kaydedildi, durum değişmedi: görev {MissionId} {Type} (araç {VehicleId}, durum {State})",
                ctx.StreamId, stored.EventType, stored.Metadata.VehicleId, mission.Status.ToWire());
        }

        if (!mission.Exists)
        {
            logger.LogWarning("Oluşturma olayı olmayan görev akışı: {MissionId}", ctx.StreamId);
            return;
        }

        await using var cmd = new NpgsqlCommand("""
            INSERT INTO missions.missions (mission_id, name, vehicle_id, state, waypoints, current_waypoint,
                                           created_by, created_at, started_at, finished_at, version, updated_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, now())
            ON CONFLICT (mission_id) DO UPDATE SET
              name = excluded.name, vehicle_id = excluded.vehicle_id, state = excluded.state,
              waypoints = excluded.waypoints, current_waypoint = excluded.current_waypoint,
              started_at = excluded.started_at, finished_at = excluded.finished_at,
              version = excluded.version, updated_at = now()
            """, ctx.Connection, ctx.Transaction);
        cmd.Parameters.AddWithValue(mission.Id);
        cmd.Parameters.AddWithValue(mission.Name);
        cmd.Parameters.Add(Nullable(mission.VehicleId, NpgsqlDbType.Text));
        cmd.Parameters.AddWithValue(mission.Status.ToWire());
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = JsonSerializer.Serialize(mission.Waypoints.Select(WaypointDto.From), EventTypeRegistry.JsonOptions),
            NpgsqlDbType = NpgsqlDbType.Jsonb,
        });
        cmd.Parameters.AddWithValue(mission.CurrentWaypoint);
        cmd.Parameters.AddWithValue(ctx.Stream[0].Metadata.UserId ?? "anonymous");
        cmd.Parameters.AddWithValue(mission.CreatedAt.ToUniversalTime());
        cmd.Parameters.Add(Nullable(mission.StartedAt?.ToUniversalTime(), NpgsqlDbType.TimestampTz));
        cmd.Parameters.Add(Nullable(mission.FinishedAt?.ToUniversalTime(), NpgsqlDbType.TimestampTz));
        cmd.Parameters.AddWithValue(mission.Version);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Görevi kayıttan kurar ve her olay için "durum makinesine uydu mu" bilgisini döner
    /// (projeksiyondaki uyarı ve paneldeki zaman çizelgesi aynı hesabı kullanır).
    /// </summary>
    public static (Mission Mission, IReadOnlyList<(StoredEvent Stored, bool Applied)> Trace) Rebuild(
        EventTypeRegistry registry, Guid missionId, IReadOnlyList<StoredEvent> stream)
    {
        var trace = new List<(StoredEvent, bool)>(stream.Count);
        var i = 0;
        var mission = Mission.Rehydrate(missionId, stream.Select(registry.Deserialize),
            (_, applied) => trace.Add((stream[i++], applied)));
        return (mission, trace);
    }

    private static NpgsqlParameter Nullable(object? value, NpgsqlDbType type) =>
        new() { Value = value ?? DBNull.Value, NpgsqlDbType = type };
}
