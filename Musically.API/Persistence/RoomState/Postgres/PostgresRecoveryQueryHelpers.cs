using Dapper;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

internal static class PostgresRecoveryQueryHelpers
{
    private const string ExpireAbandonedRoomsSql = """
        WITH expired AS (
            UPDATE rooms
            SET status = 'Finished',
                heartbeat_utc = now()
            WHERE (@MaxActiveMs >= 0
                   AND status IN ('Buffering', 'Playing', 'Paused', 'RoundSummary', 'SongSummary', '1', '2', '3', '4', '6')
                   AND heartbeat_utc < now() - (@MaxActiveMs * interval '1 millisecond'))
               OR (@MaxLobbyMs >= 0
                   AND status IN ('Lobby', '0')
                   AND heartbeat_utc < now() - (@MaxLobbyMs * interval '1 millisecond'))
            RETURNING room_code
        )
        UPDATE rounds
        SET ended_at_utc = now()
        FROM expired
        WHERE rounds.room_code = expired.room_code
          AND rounds.started_at_utc IS NOT NULL
          AND rounds.ended_at_utc IS NULL;
        """;

    private const string ClaimRoomsSql = """
        WITH claimed AS (
            UPDATE rooms
            SET owner_instance_id = @OwnerInstanceId,
                heartbeat_utc = now()
            WHERE status IN ('Buffering', 'Playing', 'Paused', 'RoundSummary', 'SongSummary', '1', '2', '3', '4', '6')
              AND (heartbeat_utc < now() - (@StaleAfterMs * interval '1 millisecond')
                   OR (@IncludeOwnedOnStartup = true AND owner_instance_id = @OwnerInstanceId))
            RETURNING room_code
        )
        SELECT room_code FROM claimed ORDER BY room_code ASC;
        """;

    public static async Task<IReadOnlyList<string>> ClaimAndQueryAsync(
        NpgsqlDataSource dataSource,
        string trimmedOwner,
        long staleAfterMs,
        bool includeOwnedOnStartup,
        long? maxActiveAbandonmentMs,
        long? maxLobbyAbandonmentMs,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        long maxActiveMs = maxActiveAbandonmentMs ?? -1L;
        long maxLobbyMs = maxLobbyAbandonmentMs ?? -1L;
        if (maxActiveMs >= 0 || maxLobbyMs >= 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                ExpireAbandonedRoomsSql,
                new { MaxActiveMs = maxActiveMs, MaxLobbyMs = maxLobbyMs },
                transaction: transaction,
                cancellationToken: cancellationToken));
        }

        string[] claimedRoomCodes = (await connection.QueryAsync<string>(
            new CommandDefinition(
                ClaimRoomsSql,
                new
                {
                    OwnerInstanceId = trimmedOwner,
                    StaleAfterMs = staleAfterMs,
                    IncludeOwnedOnStartup = includeOwnedOnStartup
                },
                transaction: transaction,
                cancellationToken: cancellationToken))).ToArray();

        await transaction.CommitAsync(cancellationToken);
        return claimedRoomCodes;
    }
}
