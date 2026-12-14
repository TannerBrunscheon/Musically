using Musically.API.Game;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryRoomRecoveryStore : IRoomRecoveryStore
{
    public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
        string ownerInstanceId,
        TimeSpan staleAfter,
        bool includeOwnedOnStartup = false,
        CancellationToken cancellationToken = default)
    {
        _ = staleAfter;
        _ = includeOwnedOnStartup;
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<RecoveredRoomRecord>>([]);
    }
}
