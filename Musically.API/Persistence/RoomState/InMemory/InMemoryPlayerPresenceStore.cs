using Musically.API.Persistence.Shared;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryPlayerPresenceStore(InMemoryRoomDatabase database) : IPlayerPresenceStore
{
    public Task UpdatePlayerConnectionAsync(
        string roomCode,
        string playerSessionId,
        bool isConnected,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);

        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            room.PlayerConnections[normalizedSessionId] = isConnected;
        }

        return Task.CompletedTask;
    }
}
