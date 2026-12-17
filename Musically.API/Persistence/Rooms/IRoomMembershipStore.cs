using Musically.API.Game;
using Musically.API.Contracts;

namespace Musically.API.Persistence.Rooms;

public interface IRoomMembershipStore
{
    Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default);

    Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default);
}
