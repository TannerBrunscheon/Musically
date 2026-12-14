using Musically.API.Persistence.Shared;
using Npgsql;
using NpgsqlTypes;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresRoomEventStore(NpgsqlDataSource dataSource) : IRoomEventStore
{
    public async Task AppendEventsAsync(
        IReadOnlyList<PersistedRoomEventRecord> events,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return;
        }

        string[] roomCodes = new string[events.Count];
        long[] seqs = new long[events.Count];
        string[] eventTypes = new string[events.Count];
        int[] schemaVersions = new int[events.Count];
        string[] payloads = new string[events.Count];
        DateTimeOffset[] occurredAtUtcs = new DateTimeOffset[events.Count];

        for (int i = 0; i < events.Count; i++)
        {
            PersistedRoomEventRecord evt = events[i];
            roomCodes[i] = RoomInputGuards.ValidateRoomCodeOrThrow(evt.RoomCode);
            seqs[i] = evt.Seq;
            eventTypes[i] = evt.EventType;
            schemaVersions[i] = evt.SchemaVersion;
            payloads[i] = evt.PayloadJson;
            occurredAtUtcs[i] = evt.OccurredAtUtc;
        }

        const string sql = """
            INSERT INTO room_events (room_code, seq, event_type, schema_version, payload_jsonb, occurred_at_utc)
            SELECT r, s, t, v, p, o
            FROM UNNEST(
                @RoomCodes::varchar(12)[],
                @Seqs::bigint[],
                @EventTypes::varchar(64)[],
                @SchemaVersions::integer[],
                @Payloads::jsonb[],
                @OccurredAtUtcs::timestamptz[]) AS rows(r, s, t, v, p, o)
            ON CONFLICT (room_code, seq) DO NOTHING;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand cmd = new(sql, conn);
        cmd.Parameters.Add(new NpgsqlParameter<string[]>("RoomCodes", roomCodes));
        cmd.Parameters.Add(new NpgsqlParameter<long[]>("Seqs", seqs));
        cmd.Parameters.Add(new NpgsqlParameter<string[]>("EventTypes", eventTypes));
        cmd.Parameters.Add(new NpgsqlParameter<int[]>("SchemaVersions", schemaVersions));
        cmd.Parameters.Add(new NpgsqlParameter("Payloads", NpgsqlDbType.Array | NpgsqlDbType.Jsonb) { Value = payloads });
        cmd.Parameters.Add(new NpgsqlParameter<DateTimeOffset[]>("OccurredAtUtcs", occurredAtUtcs));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpsertSnapshotAsync(
        PersistedRoomSnapshotRecord snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(snapshot.RoomCode);

        const string sql = """
            INSERT INTO room_snapshots (room_code, seq, schema_version, snapshot_jsonb, updated_at_utc)
            VALUES (@RoomCode, @Seq, @SchemaVersion, @SnapshotJson, @UpdatedAtUtc)
            ON CONFLICT (room_code) DO UPDATE
            SET seq = EXCLUDED.seq,
                schema_version = EXCLUDED.schema_version,
                snapshot_jsonb = EXCLUDED.snapshot_jsonb,
                updated_at_utc = EXCLUDED.updated_at_utc
            WHERE EXCLUDED.seq >= room_snapshots.seq;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlCommand cmd = new(sql, conn);
        cmd.Parameters.AddWithValue("RoomCode", normalizedCode);
        cmd.Parameters.AddWithValue("Seq", snapshot.Seq);
        cmd.Parameters.AddWithValue("SchemaVersion", snapshot.SchemaVersion);
        cmd.Parameters.Add(new NpgsqlParameter("SnapshotJson", NpgsqlDbType.Jsonb) { Value = snapshot.SnapshotJson });
        cmd.Parameters.AddWithValue("UpdatedAtUtc", snapshot.UpdatedAtUtc);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<RoomEventTailResult> LoadSnapshotAndTailAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);

        const string snapshotSql = """
            SELECT room_code, seq, schema_version, snapshot_jsonb::text, updated_at_utc
            FROM room_snapshots
            WHERE room_code = @RoomCode
            LIMIT 1;
            """;

        PersistedRoomSnapshotRecord? snapshot = null;
        await using (NpgsqlCommand snapCmd = new(snapshotSql, conn))
        {
            snapCmd.Parameters.AddWithValue("RoomCode", normalizedCode);
            await using NpgsqlDataReader reader = await snapCmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                snapshot = new PersistedRoomSnapshotRecord(
                    reader.GetString(0),
                    reader.GetInt64(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetFieldValue<DateTimeOffset>(4));
            }
        }

        long afterSeq = snapshot?.Seq ?? 0;
        List<PersistedRoomEventRecord> tailEvents = await QueryEventsAsync(conn, normalizedCode, afterSeq, cancellationToken);
        return new RoomEventTailResult(snapshot, tailEvents);
    }

    public async Task<IReadOnlyList<PersistedRoomEventRecord>> LoadAllEventsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        return await QueryEventsAsync(conn, normalizedCode, afterSeq: 0, cancellationToken);
    }

    private static async Task<List<PersistedRoomEventRecord>> QueryEventsAsync(
        NpgsqlConnection conn,
        string normalizedCode,
        long afterSeq,
        CancellationToken cancellationToken)
    {
        const string eventsSql = """
            SELECT room_code, seq, event_type, schema_version, payload_jsonb::text, occurred_at_utc
            FROM room_events
            WHERE room_code = @RoomCode AND seq > @AfterSeq
            ORDER BY seq ASC;
            """;

        List<PersistedRoomEventRecord> results = [];
        await using NpgsqlCommand cmd = new(eventsSql, conn);
        cmd.Parameters.AddWithValue("RoomCode", normalizedCode);
        cmd.Parameters.AddWithValue("AfterSeq", afterSeq);

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new PersistedRoomEventRecord(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return results;
    }
}
