using Musically.API.Game;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal sealed class InterceptingRecoveryStore(
    IRoomRecoveryStore inner,
    Func<string, TimeSpan, bool, CancellationToken, Task<IReadOnlyList<RecoveredRoomRecord>>>? onClaimAbandoned = null)
    : IRoomRecoveryStore
{
    public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
        string ownerInstanceId,
        TimeSpan staleAfter,
        bool includeOwnedOnStartup = false,
        CancellationToken cancellationToken = default,
        TimeSpan? maxActiveAbandonment = null,
        TimeSpan? maxLobbyAbandonment = null) =>
        onClaimAbandoned is not null
            ? onClaimAbandoned(ownerInstanceId, staleAfter, includeOwnedOnStartup, cancellationToken)
            : inner.ClaimAbandonedActiveRoomsAsync(
                ownerInstanceId,
                staleAfter,
                includeOwnedOnStartup,
                cancellationToken,
                maxActiveAbandonment,
                maxLobbyAbandonment);
}
