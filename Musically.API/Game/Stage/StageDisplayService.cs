using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Lifecycle;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Stage;

/// <summary>
/// [Layer 3] Manages read-only Stage Display token retrieval/rotation, display joins, and paginated Stage rosters
/// while delegating room state turns lock-free to <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Feature, "Stage Display pre-grain & grain coordinator")]
public sealed class StageDisplayService(
    IGrainFactory grains,
    IRoomMembershipStore roomMembership,
    IRoomRosterReader roomRoster,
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

        IRoomGrain grain = grains.GetGrain<IRoomGrain>(normalizedCode);
        DisplayJoinCheckOutcome check = await grain.CheckDisplayJoinAsync(displayToken);

        RoomSyncSnapshotDto? dbSnapshot = null;
        RoomMusicSourceMetadata? musicSource = null;
        if (check.RequiresDbLoad)
        {
            (dbSnapshot, musicSource) =
                await roomMembership.JoinRoomAsDisplayWithMetadataAsync(normalizedCode, displayToken, cancellationToken);
        }

        await presence.UnbindIfChangedAsync(connectionId, normalizedCode, ConnectionRole.Display, playerSessionId: null, cancellationToken);

        return await grain.JoinRoomAsDisplayAsync(displayToken, connectionId, dbSnapshot, musicSource);
    }

    public async Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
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
            .TryGetDisplayPlayersPageAsync(displayToken, page, pageSize);

        if (grainResult is { ServedFromGrain: true, Page: { } pageDto })
        {
            return pageDto;
        }

        return await roomRoster.GetDisplayPlayersPageAsync(normalizedCode, displayToken, page, pageSize, cancellationToken);
    }
}
