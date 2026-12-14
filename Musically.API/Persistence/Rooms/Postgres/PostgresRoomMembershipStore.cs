using Musically.API.Game;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Npgsql;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.Postgres;

public sealed class PostgresRoomMembershipStore(NpgsqlDataSource dataSource) : IRoomMembershipStore
{
    private sealed record UpsertedPlayerRow(Guid PublicPlayerId, int TotalScore);

    public async Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsHostWithMetadataAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        PostgresRoomQueryHelpers.RoomDbRow room = await PostgresRoomQueryHelpers.LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await PostgresRoomQueryHelpers.LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await PostgresRoomQueryHelpers.LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (
            PostgresRoomQueryHelpers.BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans),
            PostgresRoomQueryHelpers.ToMusicSource(room, roundPlans));
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> RecoverHostTokenWithMetadataAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string newHostToken = SecurityGuards.GenerateHostToken();
        string newHash = SecurityGuards.HashHostToken(newHostToken);

        const string updateSql = """
            UPDATE rooms
            SET host_token_hash = @NewHash,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode
              AND host_user_id = @CallerUserId
            RETURNING
                room_code AS RoomCode,
                host_user_id AS HostUserId,
                host_token_hash AS HostTokenHash,
                display_token_hash AS DisplayTokenHash,
                status AS Status,
                current_round_number AS CurrentRoundNumber,
                total_rounds AS TotalRounds,
                songs_per_round AS SongsPerRound,
                scoring_mode AS ScoringMode,
                current_game_round_number AS CurrentGameRoundNumber,
                current_song_number AS CurrentSongNumber,
                provider_type AS ProviderType,
                external_playlist_id AS ExternalPlaylistId,
                playlist_track_ids AS PlaylistTrackIds,
                end_song_early_enabled AS EndSongEarlyEnabled,
                auto_advance_enabled AS AutoAdvanceEnabled,
                summary_duration_ms AS SummaryDurationMs,
                scoreboard_reveal_interval_ms AS ScoreboardRevealIntervalMs;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        PostgresRoomQueryHelpers.RoomDbRow? room = await connection.QuerySingleOrDefaultAsync<PostgresRoomQueryHelpers.RoomDbRow>(
            new CommandDefinition(
                updateSql,
                new { NewHash = newHash, RoomCode = normalizedCode, CallerUserId = callerUserId },
                cancellationToken: cancellationToken));

        if (room is null)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await PostgresRoomQueryHelpers.LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await PostgresRoomQueryHelpers.LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (
            new CreateRoomResultDto(room.RoomCode, newHostToken),
            PostgresRoomQueryHelpers.BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans),
            PostgresRoomQueryHelpers.ToMusicSource(room, roundPlans));
    }

    public async Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string sanitizedName = RoomInputGuards.NormalizeDisplayName(displayName, "Player");

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        PostgresRoomQueryHelpers.RoomDbRow room = await PostgresRoomQueryHelpers.LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);

        const string checkKickedSql = """
            SELECT EXISTS (
                SELECT 1
                FROM room_kicked_players
                WHERE room_code = @RoomCode
                  AND (player_session_id = @PlayerSessionId
                       OR (@UserId IS NOT NULL AND user_id = @UserId))
            );
            """;

        bool isKicked = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                checkKickedSql,
                new { RoomCode = normalizedCode, PlayerSessionId = normalizedSessionId, UserId = userId },
                cancellationToken: cancellationToken));

        if (isKicked)
        {
            throw new InvalidOperationException("Removed from room");
        }

        const string checkOwnerSql = """
            SELECT user_id
            FROM users
            WHERE lower(display_name) = lower(@DisplayName)
            LIMIT 1;
            """;

        Guid? registeredOwnerId = await connection.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(checkOwnerSql, new { DisplayName = sanitizedName }, cancellationToken: cancellationToken));

        if (registeredOwnerId is Guid ownerId && ownerId != userId)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is reserved by a registered player.");
        }

        const string checkRoomDuplicateSql = """
            SELECT EXISTS (
                SELECT 1
                FROM room_players
                WHERE room_code = @RoomCode
                  AND lower(display_name) = lower(@DisplayName)
                  AND player_session_id <> @PlayerSessionId
            );
            """;

        bool duplicateInRoom = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                checkRoomDuplicateSql,
                new { RoomCode = normalizedCode, DisplayName = sanitizedName, PlayerSessionId = normalizedSessionId },
                cancellationToken: cancellationToken));

        if (duplicateInRoom)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        const string upsertPlayerSql = """
            INSERT INTO room_players (room_code, player_session_id, user_id, display_name, is_connected, last_seen_utc)
            VALUES (@RoomCode, @PlayerSessionId, @UserId, @DisplayName, true, now())
            ON CONFLICT (room_code, player_session_id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                user_id = COALESCE(room_players.user_id, EXCLUDED.user_id),
                is_connected = true,
                last_seen_utc = now()
            RETURNING public_player_id AS PublicPlayerId, total_score AS TotalScore;
            """;

        UpsertedPlayerRow upserted;
        try
        {
            upserted = await connection.QuerySingleAsync<UpsertedPlayerRow>(
                new CommandDefinition(
                    upsertPlayerSql,
                    new
                    {
                        RoomCode = normalizedCode,
                        PlayerSessionId = normalizedSessionId,
                        UserId = userId,
                        DisplayName = sanitizedName
                    },
                    cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.", ex);
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, int activeCount) =
            await PostgresRoomQueryHelpers.LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await PostgresRoomQueryHelpers.LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);

        RoomSyncSnapshotDto snapshot = PostgresRoomQueryHelpers.BuildSnapshot(room, upserted.TotalScore, topPlayers, roundPlans);
        return new PlayerJoinResult(
            snapshot,
            activeCount,
            topPlayers,
            upserted.PublicPlayerId,
            PostgresRoomQueryHelpers.ToMusicSource(room, roundPlans));
    }

    public async Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsDisplayWithMetadataAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        PostgresRoomQueryHelpers.RoomDbRow room = await PostgresRoomQueryHelpers.LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await PostgresRoomQueryHelpers.LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await PostgresRoomQueryHelpers.LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (
            PostgresRoomQueryHelpers.BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans),
            PostgresRoomQueryHelpers.ToMusicSource(room, roundPlans));
    }
}
