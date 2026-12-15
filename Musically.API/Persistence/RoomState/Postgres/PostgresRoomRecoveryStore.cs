using Musically.API.Game;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresRoomRecoveryStore(NpgsqlDataSource dataSource) : IRoomRecoveryStore
{
    public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
        string ownerInstanceId,
        TimeSpan staleAfter,
        bool includeOwnedOnStartup = false,
        CancellationToken cancellationToken = default,
        TimeSpan? maxActiveAbandonment = null,
        TimeSpan? maxLobbyAbandonment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        long staleAfterMs = (long)Math.Max(0, staleAfter.TotalMilliseconds);
        long? maxActiveMs = maxActiveAbandonment.HasValue
            ? (long)Math.Max(0, maxActiveAbandonment.Value.TotalMilliseconds)
            : null;
        long? maxLobbyMs = maxLobbyAbandonment.HasValue
            ? (long)Math.Max(0, maxLobbyAbandonment.Value.TotalMilliseconds)
            : null;
        string trimmedOwner = ownerInstanceId.Trim();
        return PostgresRecoveryQueryHelpers.ClaimAndQueryAsync(
            dataSource,
            trimmedOwner,
            staleAfterMs,
            includeOwnedOnStartup,
            maxActiveMs,
            maxLobbyMs,
            cancellationToken);
    }
}
