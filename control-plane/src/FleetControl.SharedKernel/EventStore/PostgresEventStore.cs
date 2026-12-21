using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace FleetControl.SharedKernel.EventStore;

/// <summary>
/// <see cref="IEventStore"/>'un PostgreSQL gerçeklemesi (ham Npgsql). Tablo şablonu her şemada aynıdır:
/// <c>{schema}.events (global_seq, event_id UNIQUE, stream_id, version, event_type, payload, metadata,
/// occurred_at, recorded_at, UNIQUE(stream_id, version))</c>.
///
/// Aynı akışa eşzamanlı eklemeler işlem süresince alınan bir danışma kilidiyle
/// (<c>pg_advisory_xact_lock</c>) sıraya girer; sürüm numarası bu kilit altında verilir.
/// Varsa <see cref="IStreamProjector"/> aynı işlemin içinde çağrılır.
/// </summary>
public sealed class PostgresEventStore : IEventStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly string _schema;
    private readonly string _table;
    private readonly EventTypeRegistry _registry;
    private readonly IStreamProjector? _projector;

    private const string Columns =
        "global_seq, event_id, stream_id, version, event_type, payload::text, metadata::text, occurred_at, recorded_at";

    public PostgresEventStore(
        NpgsqlDataSource dataSource, string schema, EventTypeRegistry registry, IStreamProjector? projector = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(registry);
        // Şema adı koddan gelir; yine de SQL'e gömüldüğü için yalnız güvenli karakterler
        if (string.IsNullOrEmpty(schema) || !schema.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_'))
            throw new ArgumentException($"Geçersiz şema adı: {schema}", nameof(schema));

        _dataSource = dataSource;
        _schema = schema;
        _table = $"{schema}.events";
        _registry = registry;
        _projector = projector;
    }

    public async Task<IReadOnlyList<StoredEvent>> AppendAsync(
        Guid streamId, int expectedVersion, IReadOnlyList<NewEvent> events, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0) return [];

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockStreamAsync(conn, tx, streamId, ct);

        var current = await CurrentVersionAsync(conn, tx, streamId, ct);
        if (current != expectedVersion)
            throw new ConcurrencyException(streamId, expectedVersion, current);

        var appended = new List<StoredEvent>(events.Count);
        for (var i = 0; i < events.Count; i++)
        {
            var stored = await InsertAsync(conn, tx, streamId, expectedVersion + i + 1, events[i], ct)
                         ?? throw new InvalidOperationException($"Olay kimliği zaten kayıtlı: {events[i].EventId}");
            appended.Add(stored);
        }

        await ProjectAsync(conn, tx, streamId, appended, ct);
        await tx.CommitAsync(ct);
        return appended;
    }

    public async Task<FactAppendResult> AppendFactAsync(Guid streamId, NewEvent fact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fact);

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockStreamAsync(conn, tx, streamId, ct);

        var version = await CurrentVersionAsync(conn, tx, streamId, ct) + 1;
        var stored = await InsertAsync(conn, tx, streamId, version, fact, ct);
        if (stored is null)
        {
            await tx.RollbackAsync(ct);
            return FactAppendResult.Duplicate;
        }

        await ProjectAsync(conn, tx, streamId, [stored], ct);
        await tx.CommitAsync(ct);
        return new FactAppendResult(true, stored);
    }

    public async Task<int> AppendRawAsync(IReadOnlyList<StoredEvent> events, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0) return 0;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var accepted = 0;
        foreach (var stream in events.GroupBy(e => e.StreamId))
        {
            await LockStreamAsync(conn, tx, stream.Key, ct);
            var appended = new List<StoredEvent>();
            foreach (var e in stream.OrderBy(e => e.Version))
            {
                if (await InsertRawAsync(conn, tx, e, ct) is { } stored)
                    appended.Add(stored);
            }

            accepted += appended.Count;
            if (appended.Count > 0)
                await ProjectAsync(conn, tx, stream.Key, appended, ct);
        }

        await tx.CommitAsync(ct);
        return accepted;
    }

    public async Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(Guid streamId, CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await ReadStreamAsync(conn, null, streamId, ct);
    }

    public async Task<IReadOnlyList<StoredEvent>> ReadAllAsync(long afterGlobalSeq, int max, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        await using var cmd = _dataSource.CreateCommand(
            $"SELECT {Columns} FROM {_table} WHERE global_seq > $1 ORDER BY global_seq LIMIT $2");
        cmd.Parameters.AddWithValue(afterGlobalSeq);
        cmd.Parameters.AddWithValue(max);
        return await ReadAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<StoredEvent>> ReadSettledAsync(
        long afterGlobalSeq, int max, double settleSeconds, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        ArgumentOutOfRangeException.ThrowIfNegative(settleSeconds);
        // Aday pencere (en çok max satır) içinde, kararlılık penceresine düşen ilk satırda kesilir:
        // ondan sonraki satırlar alınırsa imleç, henüz görünmeyen küçük numaralı bir satırın önüne geçebilir.
        await using var cmd = _dataSource.CreateCommand($"""
            WITH c AS (SELECT {Columns} FROM {_table} WHERE global_seq > $1 ORDER BY global_seq LIMIT $2)
            SELECT * FROM c
            WHERE global_seq < coalesce(
              (SELECT min(global_seq) FROM c WHERE recorded_at >= now() - make_interval(secs => $3)),
              9223372036854775807)
            ORDER BY global_seq
            """);
        cmd.Parameters.AddWithValue(afterGlobalSeq);
        cmd.Parameters.AddWithValue(max);
        cmd.Parameters.AddWithValue(settleSeconds);
        return await ReadAsync(cmd, ct);
    }

    public async Task<long> CountAfterAsync(long afterGlobalSeq, CancellationToken ct = default)
    {
        await using var cmd = _dataSource.CreateCommand($"SELECT count(*) FROM {_table} WHERE global_seq > $1");
        cmd.Parameters.AddWithValue(afterGlobalSeq);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    // --- yardımcılar ---

    private Task LockStreamAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid streamId, CancellationToken ct)
    {
        // Kilit anahtarı şemayı da içerir: missions ve alarms akışları birbirini beklemez
        var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", conn, tx);
        cmd.Parameters.AddWithValue($"{_schema}/{streamId}");
        return ExecuteAndDisposeAsync(cmd, ct);
    }

    private static async Task ExecuteAndDisposeAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using (cmd) await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<int> CurrentVersionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid streamId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"SELECT coalesce(max(version), 0) FROM {_table} WHERE stream_id = $1", conn, tx);
        cmd.Parameters.AddWithValue(streamId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    private async Task<StoredEvent?> InsertAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid streamId, int version, NewEvent e, CancellationToken ct)
    {
        var type = _registry.NameOf(e.Data);
        var payload = _registry.Serialize(e.Data);
        return await InsertCoreAsync(conn, tx, e.EventId, streamId, version, type, payload, e.Metadata,
            e.Data.OccurredAt, recordedAt: null, ct);
    }

    private Task<StoredEvent?> InsertRawAsync(NpgsqlConnection conn, NpgsqlTransaction tx, StoredEvent e, CancellationToken ct) =>
        InsertCoreAsync(conn, tx, e.EventId, e.StreamId, e.Version, e.EventType, e.Payload.GetRawText(), e.Metadata,
            e.OccurredAt, e.RecordedAt, ct);

    private async Task<StoredEvent?> InsertCoreAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid eventId, Guid streamId, int version, string type,
        string payload, EventMetadata metadata, DateTimeOffset occurredAt, DateTimeOffset? recordedAt, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"""
            INSERT INTO {_table} (event_id, stream_id, version, event_type, payload, metadata, occurred_at, recorded_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, coalesce($8, now()))
            ON CONFLICT (event_id) DO NOTHING
            RETURNING {Columns}
            """, conn, tx);
        cmd.Parameters.AddWithValue(eventId);
        cmd.Parameters.AddWithValue(streamId);
        cmd.Parameters.AddWithValue(version);
        cmd.Parameters.AddWithValue(type);
        cmd.Parameters.Add(new NpgsqlParameter { Value = payload, NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = JsonSerializer.Serialize(metadata, EventTypeRegistry.JsonOptions),
            NpgsqlDbType = NpgsqlDbType.Jsonb,
        });
        cmd.Parameters.AddWithValue(occurredAt.ToUniversalTime());
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = recordedAt?.ToUniversalTime() is { } r ? r : DBNull.Value,
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
        });
        var rows = await ReadAsync(cmd, ct);
        return rows.Count == 0 ? null : rows[0];
    }

    private async Task ProjectAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid streamId, IReadOnlyList<StoredEvent> appended, CancellationToken ct)
    {
        if (_projector is null) return;
        var stream = await ReadStreamAsync(conn, tx, streamId, ct);
        await _projector.ProjectAsync(new ProjectionContext(conn, tx, streamId, stream, appended), ct);
    }

    private async Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, Guid streamId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"SELECT {Columns} FROM {_table} WHERE stream_id = $1 ORDER BY version", conn, tx);
        cmd.Parameters.AddWithValue(streamId);
        return await ReadAsync(cmd, ct);
    }

    private static async Task<IReadOnlyList<StoredEvent>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var result = new List<StoredEvent>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            using var payload = JsonDocument.Parse(reader.GetString(5));
            var metadata = JsonSerializer.Deserialize<EventMetadata>(reader.GetString(6), EventTypeRegistry.JsonOptions)
                           ?? new EventMetadata(EventSources.Server);
            result.Add(new StoredEvent(
                GlobalSeq: reader.GetInt64(0),
                EventId: reader.GetGuid(1),
                StreamId: reader.GetGuid(2),
                Version: reader.GetInt32(3),
                EventType: reader.GetString(4),
                Payload: payload.RootElement.Clone(),
                Metadata: metadata,
                OccurredAt: reader.GetFieldValue<DateTimeOffset>(7),
                RecordedAt: reader.GetFieldValue<DateTimeOffset>(8)));
        }

        return result;
    }
}
