using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// [Layer 1] Pre-grain coordinator for host/player joins, host token recovery, connected lobby rosters,
/// and guest session claim linking across active <see cref="IRoomGrain"/> instances.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed class RoomMembershipService(
    RoomRegistry registry,
    ActiveRoomRegistry activeRooms,
    IGrainFactory grains,
    IRoomMembershipStore roomMembership,
    IRoomRosterReader roomRoster,
    ConnectionPresenceService presence)
{
    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await roomMembership.JoinRoomAsHostWithMetadataAsync(
                roomCode,
                hostToken,
                callerUserId,
                cancellationToken);

        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        await presence.UnbindIfChangedAsync(
            connectionId,
            dbSnapshot.RoomCode,
            ConnectionRole.Host,
            playerSessionId: null,
            cancellationToken);

        return await grains.GetGrain<IRoomGrain>(dbSnapshot.RoomCode).BindJoinedHostAsync(
            dbSnapshot,
            callerUserId,
            hostTokenHash,
            connectionId,
            musicSource,
            isRecovery: false);
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await roomMembership.RecoverHostTokenWithMetadataAsync(roomCode, callerUserId, cancellationToken);

        string newHash = SecurityGuards.HashHostToken(credentials.HostToken);
        await presence.UnbindIfChangedAsync(
            connectionId,
            credentials.RoomCode,
            ConnectionRole.Host,
            playerSessionId: null,
            cancellationToken);

        RoomSyncSnapshotDto snapshot = await grains.GetGrain<IRoomGrain>(credentials.RoomCode).BindJoinedHostAsync(
            dbSnapshot,
            callerUserId,
            newHash,
            connectionId,
            musicSource,
            isRecovery: true);

        return (credentials, snapshot);
    }

    public async Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        string preNormalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string preNormalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        if (activeRooms.IsActive(preNormalizedCode) || registry.Rooms.ContainsKey(preNormalizedCode))
        {
            if (await grains.GetGrain<IRoomGrain>(preNormalizedCode).IsPlayerKickedAsync(preNormalizedSid, userId))
            {
                throw new InvalidOperationException("Removed from room");
            }
        }

        PlayerJoinResult directoryResult = await roomMembership.JoinRoomAsPlayerAsync(
            roomCode,
            playerSessionId,
            userId,
            displayName,
            cancellationToken);

        string normalizedCode = directoryResult.Snapshot.RoomCode;
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string sanitizedName = RoomInputGuards.NormalizeDisplayName(displayName, "Player");

        await presence.UnbindIfChangedAsync(
            connectionId,
            normalizedCode,
            ConnectionRole.Player,
            normalizedSid,
            cancellationToken);

        return await grains.GetGrain<IRoomGrain>(normalizedCode).BindJoinedPlayerAsync(
            directoryResult,
            normalizedSid,
            userId,
            sanitizedName,
            connectionId);
    }

    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (activeRooms.IsActive(normalizedCode) || registry.Rooms.ContainsKey(normalizedCode))
        {
            RoomPlayersPageDto? livePage = await grains.GetGrain<IRoomGrain>(normalizedCode)
                .GetRoomPlayersPageAsync(callerUserId, page, pageSize);
            if (livePage is not null)
            {
                return livePage;
            }
        }

        return await roomRoster.GetRoomPlayersPageAsync(normalizedCode, callerUserId, page, pageSize, cancellationToken);
    }

    public async Task LinkClaimedPlayerSessionAsync(
        string normalizedPlayerSessionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);
        HashSet<string> candidateCodes = [.. activeRooms.GetActiveRoomCodes(), .. registry.Rooms.Keys];

        foreach (string roomCode in candidateCodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await grains.GetGrain<IRoomGrain>(roomCode).LinkClaimedPlayerSessionAsync(normalizedSid, userId);
        }
    }
}
