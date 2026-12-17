using Dapper;
using Npgsql;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.Postgres;

/// <summary>
/// Single-responsibility PostgreSQL auth reads for room membership/ownership checks.
/// Read-model snapshot queries live in <see cref="PostgresRoomQueryHelpers"/>.
/// </summary>
internal static class PostgresRoomAuthQueryHelpers
{
    internal sealed record HostOwnerRow(string RoomCode, Guid HostUserId);

    internal sealed record HostAuthRow(string RoomCode, Guid HostUserId, string HostTokenHash);

    internal sealed record DisplayAuthRow(string RoomCode, string? DisplayTokenHash);

    public static async Task<HostOwnerRow> LoadHostOwnerOrThrowAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                room_code AS RoomCode,
                host_user_id AS HostUserId
            FROM rooms
            WHERE room_code = @RoomCode;
            """;

        HostOwnerRow? room = await connection.QuerySingleOrDefaultAsync<HostOwnerRow>(
            new CommandDefinition(sql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        return room ?? throw new InvalidOperationException($"Room '{roomCode}' was not found.");
    }

    public static async Task<HostAuthRow> LoadHostAuthOrThrowAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                room_code AS RoomCode,
                host_user_id AS HostUserId,
                host_token_hash AS HostTokenHash
            FROM rooms
            WHERE room_code = @RoomCode;
            """;

        HostAuthRow? room = await connection.QuerySingleOrDefaultAsync<HostAuthRow>(
            new CommandDefinition(sql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        return room ?? throw new InvalidOperationException($"Room '{roomCode}' was not found.");
    }

    public static async Task<DisplayAuthRow> LoadDisplayAuthOrThrowAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                room_code AS RoomCode,
                display_token_hash AS DisplayTokenHash
            FROM rooms
            WHERE room_code = @RoomCode;
            """;

        DisplayAuthRow? room = await connection.QuerySingleOrDefaultAsync<DisplayAuthRow>(
            new CommandDefinition(sql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        return room ?? throw new InvalidOperationException($"Room '{roomCode}' was not found.");
    }

    public static async Task<string> UpdateHostTokenHashOrThrowAsync(
        NpgsqlConnection connection,
        string roomCode,
        Guid callerUserId,
        string newHostTokenHash,
        CancellationToken cancellationToken)
    {
        const string updateSql = """
            UPDATE rooms
            SET host_token_hash = @NewHash,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode
              AND host_user_id = @CallerUserId
            RETURNING room_code AS RoomCode;
            """;

        string? recoveredRoomCode = await connection.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(
                updateSql,
                new { NewHash = newHostTokenHash, RoomCode = roomCode, CallerUserId = callerUserId },
                cancellationToken: cancellationToken));

        if (string.IsNullOrEmpty(recoveredRoomCode))
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        return recoveredRoomCode;
    }
}
