namespace Musically.API.Persistence.RoomState;

public interface IPlayerPresenceStore
{
    Task UpdatePlayerConnectionAsync(
        string roomCode,
        string playerSessionId,
        bool isConnected,
        CancellationToken cancellationToken = default);
}
