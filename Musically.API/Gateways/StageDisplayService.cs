using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Gateways;

/// <summary>
/// Edge coordinator managing Stage Display token retrieval/rotation, display joins, and paginated Stage rosters
/// while delegating room state turns lock-free to <see cref="IRoomGrain"/>.
/// </summary>
public sealed class StageDisplayService(
    IGrainFactory grains,
    ConnectionPresenceService presence)
{
    public Task<DisplayTokenResultDto> GetDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetOrRotateDisplayTokenAsync(hostUserId, hostToken, forceRotate: false);

    public Task<DisplayTokenResultDto> RegenerateDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetOrRotateDisplayTokenAsync(hostUserId, hostToken, forceRotate: true);

    public async Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string roomCode,
        string displayToken,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        await presence.UnbindIfChangedAsync(connectionId, normalizedCode, ConnectionRole.Display, playerSessionId: null, cancellationToken);
        return await grains.GetGrain<IRoomGrain>(normalizedCode).JoinRoomAsDisplayAsync(displayToken, connectionId);
    }

    public async Task<RoomPlayersPageDto> GetStageDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        DisplayPlayersPageOutcome grainResult = await grains.GetGrain<IRoomGrain>(normalizedCode)
            .TryGetStageDisplayPlayersPageAsync(displayToken, page, pageSize);

        if (grainResult is { ServedFromGrain: true, Page: { } pageDto })
        {
            return pageDto;
        }

        throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
    }
}
