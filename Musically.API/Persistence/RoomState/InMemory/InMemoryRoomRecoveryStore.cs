using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryRoomRecoveryStore(
    InMemoryRoomDatabase? database = null,
    TimeProvider? timeProvider = null) : IRoomRecoveryStore
{
    public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
        string ownerInstanceId,
        TimeSpan staleAfter,
        bool includeOwnedOnStartup = false,
        CancellationToken cancellationToken = default,
        TimeSpan? maxActiveAbandonment = null,
        TimeSpan? maxLobbyAbandonment = null)
    {
        _ = staleAfter;
        _ = includeOwnedOnStartup;
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
        cancellationToken.ThrowIfCancellationRequested();

        if (database is not null && (maxActiveAbandonment.HasValue || maxLobbyAbandonment.HasValue))
        {
            DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();
            foreach (InMemoryRoomEntry room in database.Rooms.Values)
            {
                lock (room)
                {
                    if (room.Status == RoomStatus.Finished)
                    {
                        continue;
                    }

                    TimeSpan age = now - room.HeartbeatUtc;
                    bool expiredLobby = room.Status == RoomStatus.Lobby &&
                        maxLobbyAbandonment.HasValue &&
                        age > maxLobbyAbandonment.Value;
                    bool expiredActive = room.Status != RoomStatus.Lobby &&
                        maxActiveAbandonment.HasValue &&
                        age > maxActiveAbandonment.Value;

                    if (expiredLobby || expiredActive)
                    {
                        room.Status = RoomStatus.Finished;
                    }
                }
            }
        }

        return Task.FromResult<IReadOnlyList<RecoveredRoomRecord>>([]);
    }
}
