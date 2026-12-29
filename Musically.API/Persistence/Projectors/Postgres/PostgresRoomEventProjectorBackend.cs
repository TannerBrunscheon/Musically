using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Shared;
using Npgsql;
using NpgsqlTypes;

namespace Musically.API.Persistence.Projectors.Postgres;

internal sealed class PostgresRoomEventProjectorBackend(NpgsqlDataSource dataSource) : IRoomEventProjectorBackend
{
    public async Task ProjectStartedRoundAsync(
        RoomEventEnvelope envelope,
        RoundStartedEvent evt,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(envelope.RoomCode);

        const string insertRoundSql = """
            INSERT INTO rounds (
                round_id, room_code, round_number, game_round_number, song_number, track_id, reveal_seed
            ) VALUES (
                @RoundId, @RoomCode, @RoundNumber, @GameRoundNumber, @SongNumber, @TrackId, @RevealSeed
            )
            ON CONFLICT (round_id) DO NOTHING;
            """;

        const string updateRoomSql = """
            UPDATE rooms
            SET current_round_number = @RoundNumber,
                current_game_round_number = @GameRoundNumber,
                current_song_number = @SongNumber,
                status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        string resetPlayerRoundSql = evt.SongNumber == 1
            ? """
              UPDATE room_players
              SET current_round_score = 0,
                  current_song_score = 0,
                  last_song_points = NULL
              WHERE room_code = @RoomCode;
              """
            : """
              UPDATE room_players
              SET current_song_score = 0,
                  last_song_points = NULL
              WHERE room_code = @RoomCode;
              """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertRoundSql,
                new
                {
                    evt.RoundId,
                    RoomCode = normalizedCode,
                    evt.RoundNumber,
                    evt.GameRoundNumber,
                    evt.SongNumber,
                    evt.Track.TrackId,
                    evt.RevealSeed
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        await connection.ExecuteAsync(
            new CommandDefinition(
                updateRoomSql,
                new
                {
                    RoomCode = normalizedCode,
                    evt.RoundNumber,
                    evt.GameRoundNumber,
                    evt.SongNumber,
                    Status = nameof(RoomStatus.Buffering)
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        await connection.ExecuteAsync(
            new CommandDefinition(
                resetPlayerRoundSql,
                new { RoomCode = normalizedCode },
                transaction: transaction,
                cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ProjectPlaybackStartedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        const string sql = """
            UPDATE rounds
            SET started_at_utc = @StartedAtUtc
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                RoundId = roundId,
                StartedAtUtc = startedAtUtc.UtcDateTime,
                Status = nameof(RoomStatus.Playing)
            },
            cancellationToken);
    }

    public async Task ProjectPartSolvedBatchAsync(
        IReadOnlyList<ProjectedRoomEventItem> solves,
        CancellationToken cancellationToken = default)
    {
        if (solves.Count == 0)
        {
            return;
        }

        Dictionary<(string RoomCode, string PlayerSessionId), (string RoomCode, string Sid, Guid? UserId, string DisplayName, int TotalScore)> playerUpdates = [];
        foreach (ProjectedRoomEventItem item in solves)
        {
            PartSolvedEvent ps = (PartSolvedEvent)item.Envelope.Payload.Value!;
            string roomCode = RoomInputGuards.ValidateRoomCodeOrThrow(item.Envelope.RoomCode);
            string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(ps.PlayerSessionId);
            int totalScore = item.Projection?.AuthoritativeTotalScore ?? ps.PointsAwarded;
            string displayName = NormalizeDisplayName(item.Projection?.DisplayName ?? ps.DisplayName);

            (string RoomCode, string Sid) key = (roomCode, sid);
            if (playerUpdates.TryGetValue(key, out (string RoomCode, string Sid, Guid? UserId, string DisplayName, int TotalScore) existing))
            {
                int mergedScore = item.Projection?.AuthoritativeTotalScore is int authTotal
                    ? Math.Max(existing.TotalScore, authTotal)
                    : existing.TotalScore + ps.PointsAwarded;
                playerUpdates[key] = (
                    roomCode,
                    sid,
                    ps.UserId ?? existing.UserId,
                    string.IsNullOrWhiteSpace(displayName) ? existing.DisplayName : displayName,
                    mergedScore);
            }
            else
            {
                playerUpdates[key] = (roomCode, sid, ps.UserId, displayName, totalScore);
            }
        }

        const string upsertPlayerSql = """
            INSERT INTO room_players (
                room_code, player_session_id, user_id, display_name, total_score, is_connected, last_seen_utc
            ) VALUES (
                @RoomCode, @PlayerSessionId, @UserId, @DisplayName, @AuthoritativeTotalScore, true, now()
            )
            ON CONFLICT (room_code, player_session_id) DO UPDATE
            SET total_score = GREATEST(room_players.total_score, EXCLUDED.total_score),
                user_id = COALESCE(room_players.user_id, EXCLUDED.user_id),
                last_seen_utc = now();
            """;

        const string insertRoundResultSql = """
            INSERT INTO round_results (
                round_id, room_code, round_number, track_id, player_session_id,
                solve_target, user_id, points_awarded, solve_time_ms, created_at_utc
            )
            SELECT
                @RoundId,
                @RoomCode,
                COALESCE(@RoundNumber, r.round_number),
                r.track_id,
                @PlayerSessionId,
                @SolveTarget,
                COALESCE(
                    @UserId,
                    (SELECT rp.user_id
                     FROM room_players rp
                     WHERE rp.room_code = @RoomCode
                       AND rp.player_session_id = @PlayerSessionId)
                ),
                @PointsAwarded,
                @SolveTimeMs,
                @SolvedAtUtc
            FROM rounds r
            WHERE r.round_id = @RoundId
            ON CONFLICT (round_id, player_session_id, solve_target) DO NOTHING;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using NpgsqlBatch dbBatch = new(connection, transaction);

        foreach ((string roomCode, string sid, Guid? userId, string displayName, int totalScore) in playerUpdates.Values)
        {
            NpgsqlBatchCommand playerCmd = new(upsertPlayerSql);
            playerCmd.Parameters.AddWithValue("RoomCode", NpgsqlDbType.Varchar, roomCode);
            playerCmd.Parameters.AddWithValue("PlayerSessionId", NpgsqlDbType.Text, sid);
            playerCmd.Parameters.AddWithValue("UserId", NpgsqlDbType.Uuid, (object?)userId ?? DBNull.Value);
            playerCmd.Parameters.AddWithValue("DisplayName", NpgsqlDbType.Text, displayName);
            playerCmd.Parameters.AddWithValue("AuthoritativeTotalScore", NpgsqlDbType.Integer, totalScore);
            dbBatch.BatchCommands.Add(playerCmd);
        }

        foreach (ProjectedRoomEventItem item in solves)
        {
            PartSolvedEvent ps = (PartSolvedEvent)item.Envelope.Payload.Value!;
            string roomCode = RoomInputGuards.ValidateRoomCodeOrThrow(item.Envelope.RoomCode);
            string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(ps.PlayerSessionId);
            NpgsqlBatchCommand resultCmd = new(insertRoundResultSql);
            resultCmd.Parameters.AddWithValue("RoundId", NpgsqlDbType.Uuid, ps.RoundId);
            resultCmd.Parameters.AddWithValue("RoomCode", NpgsqlDbType.Varchar, roomCode);
            resultCmd.Parameters.AddWithValue("RoundNumber", NpgsqlDbType.Integer, (object?)item.Projection?.RoundNumber ?? DBNull.Value);
            resultCmd.Parameters.AddWithValue("PlayerSessionId", NpgsqlDbType.Text, sid);
            resultCmd.Parameters.AddWithValue("SolveTarget", NpgsqlDbType.Text, ps.Target.ToWire());
            resultCmd.Parameters.AddWithValue("UserId", NpgsqlDbType.Uuid, (object?)ps.UserId ?? DBNull.Value);
            resultCmd.Parameters.AddWithValue("PointsAwarded", NpgsqlDbType.Integer, ps.PointsAwarded);
            resultCmd.Parameters.AddWithValue("SolveTimeMs", NpgsqlDbType.Integer, ps.SolveTimeMs);
            resultCmd.Parameters.AddWithValue("SolvedAtUtc", NpgsqlDbType.TimestampTz, item.Envelope.OccurredAtUtc.ToUniversalTime());
            dbBatch.BatchCommands.Add(resultCmd);
        }

        await dbBatch.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ProjectHostTokenRecoveredAsync(
        string roomCode,
        string newHostTokenHash,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            "UPDATE rooms SET host_token_hash = @HostTokenHash WHERE room_code = @RoomCode;",
            new { RoomCode = normalizedCode, HostTokenHash = newHostTokenHash },
            cancellationToken);
    }

    public async Task ProjectRoomStatusAsync(
        string roomCode,
        RoomStatus status,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            "UPDATE rooms SET status = @Status, heartbeat_utc = now() WHERE room_code = @RoomCode;",
            new { RoomCode = normalizedCode, Status = status.ToString() },
            cancellationToken);
    }

    public async Task ProjectPlayerJoinedAsync(
        string roomCode,
        PlayerJoinedEvent evt,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(evt.PlayerSessionId);
        const string sql = """
            UPDATE room_players
            SET is_connected = true,
                display_name = @DisplayName,
                user_id = COALESCE(room_players.user_id, @UserId),
                last_seen_utc = now()
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                PlayerSessionId = sid,
                DisplayName = NormalizeDisplayName(evt.DisplayName),
                evt.UserId
            },
            cancellationToken);
    }

    public async Task ProjectPlayerClaimedAsync(
        string roomCode,
        PlayerClaimedEvent evt,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(evt.PlayerSessionId);
        const string sql = """
            UPDATE room_players
            SET user_id = COALESCE(user_id, @UserId)
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new { RoomCode = normalizedCode, PlayerSessionId = sid, evt.UserId },
            cancellationToken);
    }

    private static string NormalizeDisplayName(string value)
    {
        string trimmed = string.IsNullOrWhiteSpace(value) ? "Player" : value.Trim();
        return trimmed.Length > 40 ? trimmed[..40] : trimmed;
    }
}
