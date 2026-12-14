using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// Manages host/player joins, host token recovery, connected lobby rosters, and guest session claim linking
/// over <see cref="RoomRegistry"/>.
/// </summary>
public sealed class RoomMembershipService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomMembershipStore roomMembership,
    IRoomRosterReader roomRoster,
    ConnectionPresenceService presence,
    TimeProvider timeProvider)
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
        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);

        await presence.UnbindIfChangedAsync(connectionId, dbSnapshot.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);
        return registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers);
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
        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, newHash, musicSource);

        await presence.UnbindIfChangedAsync(connectionId, credentials.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);
        RoomSyncSnapshotDto snapshot = registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            newHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers,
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
        if (registry.Rooms.TryGetValue(preNormalizedCode, out RoomRuntimeState? existingRoom))
        {
            await using RoomLockHandle preLock = await existingRoom.AcquireLockAsync(cancellationToken);
            if (existingRoom.IsPlayerKicked(preNormalizedSid, userId))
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

        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        await presence.UnbindIfChangedAsync(connectionId, normalizedCode, ConnectionRole.Player, normalizedSid, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, directoryResult.MusicSource);

        bool duplicateInMemory = state.PlayersBySessionId.Values.Any(p =>
            !string.Equals(p.PlayerSessionId, normalizedSid, StringComparison.Ordinal) &&
            string.Equals(p.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
        if (duplicateInMemory)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        state.RecordAndApplyEvent(
            new PlayerJoinedEvent(
                normalizedSid,
                directoryResult.CallerPublicPlayerId,
                userId,
                sanitizedName,
                directoryResult.Snapshot.CallerTotalScore),
            now);

        RoomPlayerState player = state.PlayersBySessionId[normalizedSid];
        player.ConnectionIds.Add(connectionId);
        registry.Connections[connectionId] = new ConnectionBinding(normalizedCode, ConnectionRole.Player, normalizedSid);

        RoomSyncSnapshotDto liveSnapshot = state.BuildSyncSnapshot(
            callerPlayerSessionId: normalizedSid,
            includeHostPlayback: false,
            nowUtc: now);

        int activeCount = Math.Max(state.ActiveConnectedPlayerCount, directoryResult.ActivePlayerCount);
        return new PlayerJoinResult(
            liveSnapshot,
            activeCount,
            liveSnapshot.TopPlayers,
            player.PublicPlayerId);
    }

    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state))
        {
            await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
            if (state.HostUserId != Guid.Empty)
            {
                if (state.HostUserId != callerUserId)
                {
                    throw new InvalidOperationException("Room not found or caller is not the room host.");
                }

                return state.BuildConnectedPlayersPage(page, pageSize);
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

        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            LinkClaimedPlayerOutcome outcome;
            await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
            {
                outcome = LifecycleDecisions.DecideLinkClaimedPlayer(state, normalizedSid, userId, timeProvider.GetUtcNow());
                roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting SignalR broadcast.
            }

            if (outcome is ClaimedPlayerUpdated updated)
            {
                await broadcaster.HostAndDisplay(updated.RoomCode)
                    .RoomRosterUpdated(updated.ActivePlayerCount, updated.TopPlayers);
            }
        }
    }
}
