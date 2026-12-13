using Musically.API.Contracts;

namespace Musically.API.Persistence.Rooms;

public interface IRoomCreationStore
{
    Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<Guid>? playlistTrackIds = null,
        CreateRoomHierarchyOptions? hierarchyOptions = null,
        CancellationToken cancellationToken = default);
}
