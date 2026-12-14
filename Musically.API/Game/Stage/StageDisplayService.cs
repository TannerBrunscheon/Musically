using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Lifecycle;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Stage;

/// <summary>
/// Manages read-only Stage Display token retrieval/rotation, display joins, and paginated Stage rosters.
/// </summary>
public sealed class StageDisplayService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomMembershipStore roomMembership,
    IRoomRosterReader roomRoster,
    IRoomLifecycleStore roomLifecycle,
    ConnectionPresenceService presence,
    TimeProvider timeProvider)
{
    public Task<DisplayTokenResultDto> GetDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        GetOrRotateDisplayTokenAsync(roomCode, hostUserId, hostToken, forceRotate: false, cancellationToken);

    public Task<DisplayTokenResultDto> RegenerateDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        GetOrRotateDisplayTokenAsync(roomCode, hostUserId, hostToken, forceRotate: true, cancellationToken);

    private async Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool forceRotate,
        CancellationToken cancellationToken)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DisplayTokenOutcome outcome;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            outcome = StageDisplayDecisions.DecideGetOrRotateDisplayToken(
                state,
                hostUserId,
                hostToken,
                forceRotate,
                registry.Connections,
                timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        switch (outcome)
        {
            case ExistingDisplayTokenValid existing:
                return existing.Result;

            case RotatedDisplayToken rotated:
                await roomLifecycle.UpdateDisplayTokenHashAsync(rotated.RoomCode, rotated.NewHashToPersist, cancellationToken);

                if (rotated.RevokedConnectionIds.Length > 0)
                {
                    string displayGroup = GameGroupNames.DisplayGroup(rotated.RoomCode);
                    foreach (string revokedId in rotated.RevokedConnectionIds)
                    {
                        await broadcaster.Client(revokedId).DisplayTokenRevoked(rotated.RoomCode);
                        await broadcaster.RemoveFromGroupAsync(revokedId, displayGroup, cancellationToken);
                    }
                }

                return rotated.Result;

            default:
                throw new InvalidOperationException($"Unexpected display token outcome: {outcome.GetType().Name}.");
        }
    }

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

        RoomRuntimeState state;
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers = null;

        if (registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? existing))
        {
            bool hasInMemoryHash;
            await using (RoomLockHandle existingLock = await existing.AcquireLockAsync(cancellationToken))
            {
                hasInMemoryHash = !string.IsNullOrWhiteSpace(existing.DisplayTokenHash);
                if (hasInMemoryHash && !SecurityGuards.VerifyHostToken(displayToken, existing.DisplayTokenHash))
                {
                    throw new InvalidOperationException("Invalid or revoked stage display link.");
                }
            }

            if (hasInMemoryHash)
            {
                state = existing;
            }
            else
            {
                (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
                    await roomMembership.JoinRoomAsDisplayWithMetadataAsync(normalizedCode, displayToken, cancellationToken);
                fallbackTopPlayers = dbSnapshot.TopPlayers;
                await using (RoomLockHandle existingLock = await existing.AcquireLockAsync(cancellationToken))
                {
                    RoomRegistry.ApplyMusicSourceIfMissingUnderLock(existing, musicSource);
                }

                state = existing;
            }
        }
        else
        {
            (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
                await roomMembership.JoinRoomAsDisplayWithMetadataAsync(normalizedCode, displayToken, cancellationToken);
            fallbackTopPlayers = dbSnapshot.TopPlayers;
            state = registry.GetOrCreateRoomFromSnapshot(dbSnapshot, Guid.Empty, string.Empty, musicSource);
        }

        await presence.UnbindIfChangedAsync(connectionId, state.RoomCode, ConnectionRole.Display, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        return StageDisplayDecisions.DecideJoinDisplay(
            state,
            displayToken,
            connectionId,
            timeProvider.GetUtcNow(),
            fallbackTopPlayers,
            registry.Connections);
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

        if (registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state))
        {
            await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(state.DisplayTokenHash))
            {
                if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
                {
                    throw new InvalidOperationException("Invalid or revoked stage display link.");
                }

                return state.BuildConnectedPlayersPage(page, pageSize);
            }
        }

        return await roomRoster.GetDisplayPlayersPageAsync(normalizedCode, displayToken, page, pageSize, cancellationToken);
    }
}
