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

    public async Task<string> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        PostgresRoomAuthQueryHelpers.HostAuthRow room =
            await PostgresRoomAuthQueryHelpers.LoadHostAuthOrThrowAsync(connection, normalizedCode, cancellationToken);

        if (room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        return room.RoomCode;
    }

    public async Task<CreateRoomResultDto> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string newHostToken = SecurityGuards.GenerateHostToken();
        string newHash = SecurityGuards.HashHostToken(newHostToken);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        string recoveredRoomCode = await PostgresRoomAuthQueryHelpers.UpdateHostTokenHashOrThrowAsync(
            connection,
            normalizedCode,
            callerUserId,
            newHash,
            cancellationToken);

        return new CreateRoomResultDto(recoveredRoomCode, newHostToken);
    }

    public async Task<PlayerJoinDirectoryResult> JoinRoomAsPlayerAsync(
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

        const string roomExistsSql = "SELECT EXISTS (SELECT 1 FROM rooms WHERE room_code = @RoomCode);";
        bool roomExists = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(roomExistsSql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));
        if (!roomExists)
        {
            throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
        }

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

        const string activeCountSql = """
            SELECT COUNT(*)::int
            FROM room_players
            WHERE room_code = @RoomCode AND is_connected = true;
            """;

        int activeCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(activeCountSql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));

        return new PlayerJoinDirectoryResult(
            normalizedCode,
            upserted.PublicPlayerId,
            upserted.TotalScore,
            activeCount);
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        PostgresRoomAuthQueryHelpers.DisplayAuthRow roomAuth =
            await PostgresRoomAuthQueryHelpers.LoadDisplayAuthOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (!SecurityGuards.VerifyHostToken(displayToken, roomAuth.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return await PostgresRoomQueryHelpers.LoadRoomSnapshotAsync(connection, normalizedCode, cancellationToken);
    }
}
