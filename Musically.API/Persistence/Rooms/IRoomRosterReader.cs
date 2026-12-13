using Musically.API.Contracts;

namespace Musically.API.Persistence.Rooms;

public interface IRoomRosterReader
{
    Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default);

    Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default);
}
