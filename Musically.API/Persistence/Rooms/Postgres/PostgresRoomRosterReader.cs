using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Npgsql;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.Postgres;

public sealed class PostgresRoomRosterReader(NpgsqlDataSource dataSource) : IRoomRosterReader
{
    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        PostgresRoomQueryHelpers.RoomDbRow room = await PostgresRoomQueryHelpers.LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        return await QueryConnectedPlayersPageAsync(connection, normalizedCode, page, clampedPageSize, cancellationToken);
    }

    public async Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        PostgresRoomQueryHelpers.RoomDbRow room = await PostgresRoomQueryHelpers.LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return await QueryConnectedPlayersPageAsync(connection, normalizedCode, page, clampedPageSize, cancellationToken);
    }

    private static async Task<RoomPlayersPageDto> QueryConnectedPlayersPageAsync(
        NpgsqlConnection connection,
        string normalizedCode,
        int page,
        int clampedPageSize,
        CancellationToken cancellationToken)
    {
        const string totalSql = """
            SELECT COUNT(*)::int
            FROM room_players
            WHERE room_code = @RoomCode
              AND is_connected = true;
            """;

        int totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(totalSql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));

        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int offset = (clampedPage - 1) * clampedPageSize;

        const string pageSql = """
            SELECT
                public_player_id AS PlayerId,
                display_name AS DisplayName,
                total_score AS TotalScore,
                (user_id IS NOT NULL) AS IsRegistered
            FROM room_players
            WHERE room_code = @RoomCode
              AND is_connected = true
            ORDER BY total_score DESC, LOWER(display_name) ASC, last_seen_utc ASC, public_player_id ASC
            LIMIT @PageSize OFFSET @Offset;
            """;

        IEnumerable<PostgresRoomQueryHelpers.PlayerDbRow> rows = await connection.QueryAsync<PostgresRoomQueryHelpers.PlayerDbRow>(
            new CommandDefinition(
                pageSql,
                new { RoomCode = normalizedCode, PageSize = clampedPageSize, Offset = offset },
                cancellationToken: cancellationToken));

        IReadOnlyList<PlayerSummaryDto> players = rows
            .Select(r => new PlayerSummaryDto(r.PlayerId, r.DisplayName, r.TotalScore, null, r.IsRegistered))
            .ToArray();

        return new RoomPlayersPageDto(normalizedCode, totalCount, clampedPage, clampedPageSize, totalPages, players);
    }
}
