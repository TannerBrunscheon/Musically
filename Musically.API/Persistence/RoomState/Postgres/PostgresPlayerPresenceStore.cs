using Dapper;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresPlayerPresenceStore(NpgsqlDataSource dataSource) : IPlayerPresenceStore
{
    public async Task UpdatePlayerConnectionAsync(
        string roomCode,
        string playerSessionId,
        bool isConnected,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);

        const string sql = """
            UPDATE room_players
            SET is_connected = @IsConnected,
                last_seen_utc = now()
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    RoomCode = normalizedCode,
                    PlayerSessionId = normalizedSessionId,
                    IsConnected = isConnected
                },
                cancellationToken: cancellationToken));
    }
}
