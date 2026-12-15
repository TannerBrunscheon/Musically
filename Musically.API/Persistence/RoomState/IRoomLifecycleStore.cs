using Musically.API.Contracts;

namespace Musically.API.Persistence.RoomState;

public interface IRoomLifecycleStore
{
    Task<RoomStatus?> GetRoomStatusAsync(
        string roomCode,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetOpenRoomCodesByHostAsync(
        Guid hostUserId,
        CancellationToken cancellationToken = default);

    Task FinishRoomAsync(
        string roomCode,
        CancellationToken cancellationToken = default);

    Task UpdateHeartbeatAsync(
        string roomCode,
        string ownerInstanceId,
        CancellationToken cancellationToken = default);

    Task UpdateHeartbeatsAsync(
        IReadOnlyCollection<string> roomCodes,
        string ownerInstanceId,
        CancellationToken cancellationToken = default);

    Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default);

    Task UpdateRoomOptionsAsync(
        RoomOptionsPersistenceRequest options,
        CancellationToken cancellationToken = default);
}
