using Musically.API.Game;
namespace Musically.API.Persistence.RoomState;

public interface IRoomRecoveryStore
{
    Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
        string ownerInstanceId,
        TimeSpan staleAfter,
        bool includeOwnedOnStartup = false,
        CancellationToken cancellationToken = default,
        TimeSpan? maxActiveAbandonment = null,
        TimeSpan? maxLobbyAbandonment = null);
}
