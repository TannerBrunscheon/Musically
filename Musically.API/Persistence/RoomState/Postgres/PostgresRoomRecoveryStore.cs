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
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        long staleAfterMs = (long)Math.Max(0, staleAfter.TotalMilliseconds);
        string trimmedOwner = ownerInstanceId.Trim();
        return PostgresRecoveryQueryHelpers.ClaimAndQueryAsync(
            dataSource,
            trimmedOwner,
            staleAfterMs,
            includeOwnedOnStartup,
            cancellationToken);
    }
}
