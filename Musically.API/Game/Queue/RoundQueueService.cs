using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Queue;

/// <summary>
/// Manages host-only pre-materialized round queue inspection and unlocked song/playlist mutations.
/// </summary>
public sealed class RoundQueueService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoundStore roundStore,
    TimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null)
{
    private readonly QueueTrackResolver _trackResolver = new(roundStore, providerRegistry);

    public async Task<RoomQueueDto> GetUpcomingQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        List<Guid> missingIds = [];

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            QueueValidationHelpers.CollectMissingTrackIdsUnderLock(state, missingIds, includePools: false);
            if (missingIds.Count == 0)
            {
                return state.BuildRoomQueue();
            }
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting track store lookup.
        }

        await _trackResolver.HydrateMissingTrackMetadataAsync(state, missingIds, cancellationToken);

        await using RoomLockHandle postLock = await state.AcquireLockAsync(cancellationToken);
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        return state.BuildRoomQueue();
    }

    public async Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracksAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query = null,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        int clampedLimit = Math.Clamp(limit, 1, 50);
        string trimmedQuery = query?.Trim() ?? string.Empty;
        List<Guid> missingIds = [];
        List<Guid> poolIds = [];

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
            CollectMissingIdsForPlan(state, plan, missingIds, poolIds);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting track store lookup.
        }

        if (missingIds.Count > 0)
        {
            await _trackResolver.HydrateMissingTrackMetadataAsync(state, missingIds, cancellationToken);
        }

        await using RoomLockHandle postLock = await state.AcquireLockAsync(cancellationToken);
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomRoundPlanState refreshedPlan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
        return QueueTrackResolver.SearchPoolMatches(state, refreshedPlan, poolIds, trimmedQuery, clampedLimit);
    }

    public async Task<RoomQueueDto> ReorderRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedUpcomingTrackIds);
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        QueueMutationDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideReorder(state, hostUserId, hostToken, gameRoundNumber, orderedUpcomingTrackIds, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> ReplaceQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        await EnsureTrackMetadataCachedAsync(state, hostUserId, hostToken, gameRoundNumber, replacementTrackId, cancellationToken);

        QueueMutationDispatch dispatch;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideReplace(state, hostUserId, hostToken, gameRoundNumber, songNumber, replacementTrackId, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> AddTrackToRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        await EnsureTrackMetadataCachedAsync(state, hostUserId, hostToken, gameRoundNumber, trackId, cancellationToken);

        QueueMutationDispatch dispatch;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideAdd(state, hostUserId, hostToken, gameRoundNumber, trackId, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> RemoveQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        QueueMutationDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideRemove(state, hostUserId, hostToken, gameRoundNumber, songNumber, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> SetRoundSongCountAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        DateTimeOffset now = timeProvider.GetUtcNow();
        await HydratePoolMetadataIfNeededAsync(state, hostUserId, hostToken, gameRoundNumber, cancellationToken);

        QueueMutationDispatch dispatch;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideSetSongCount(state, hostUserId, hostToken, gameRoundNumber, targetSongCount, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> ShuffleRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        await HydratePoolMetadataIfNeededAsync(state, hostUserId, hostToken, gameRoundNumber, cancellationToken);

        QueueMutationDispatch dispatch;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideShuffle(state, hostUserId, hostToken, gameRoundNumber, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    public async Task<RoomQueueDto> UpdateRoundPlaylistAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string providerType,
        string? externalPlaylistId,
        string? playlistName,
        CancellationToken cancellationToken = default)
    {
        if (providerRegistry is null)
        {
            throw new InvalidOperationException("Music provider registry is not available for playlist switching.");
        }

        RoomRuntimeState state = registry.RequireRoom(roomCode);
        string normalizedProvider = providerRegistry.NormalizeProviderType(providerType);
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId) ? null : externalPlaylistId.Trim();
        string? normalizedPlaylistName = string.IsNullOrWhiteSpace(playlistName)
            ? (string.Equals(normalizedProvider, "local", StringComparison.OrdinalIgnoreCase) ? "Built-in Demo Pack" : null)
            : playlistName.Trim();

        await using (RoomLockHandle checkLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            QueueValidationHelpers.EnsureRoundUnstartedUnderLock(state, gameRoundNumber);
            checkLock.Release(); // Hot-path invariant: release per-room lock before resolving external playlist tracks.
        }

        (IReadOnlyList<ResolvedMusicTrack> resolvedList, Guid[] distinctIds) = await _trackResolver.ResolvePlaylistAsync(
            hostUserId,
            gameRoundNumber,
            normalizedProvider,
            normalizedPlaylistId,
            cancellationToken);

        QueueMutationDispatch dispatch;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = QueuePlanMutationHelper.DecideUpdatePlaylist(
                state,
                hostUserId,
                hostToken,
                gameRoundNumber,
                normalizedProvider,
                normalizedPlaylistId,
                normalizedPlaylistName,
                resolvedList,
                distinctIds,
                timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        return await DispatchMutationAsync(dispatch, cancellationToken);
    }

    private async Task EnsureTrackMetadataCachedAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        CancellationToken cancellationToken)
    {
        bool needsMetadata;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
            QueueValidationHelpers.ValidateTrackInRoundPool(plan, trackId);
            needsMetadata = !state.TrackMetadataById.ContainsKey(trackId);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting track store lookup.
        }

        if (needsMetadata)
        {
            await _trackResolver.HydrateMissingTrackMetadataAsync(state, [trackId], cancellationToken);
        }
    }

    private async Task HydratePoolMetadataIfNeededAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        CancellationToken cancellationToken)
    {
        List<Guid> missingPoolMetadata = [];
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = QueueValidationHelpers.RequireRoundPlanUnderLock(state, gameRoundNumber);
            CollectMissingIdsForPlan(state, plan, missingPoolMetadata, poolIds: null);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting track store lookup.
        }

        if (missingPoolMetadata.Count > 0)
        {
            await _trackResolver.HydrateMissingTrackMetadataAsync(state, missingPoolMetadata, cancellationToken);
        }
    }

    private static void CollectMissingIdsForPlan(
        RoomRuntimeState state,
        RoomRoundPlanState plan,
        List<Guid> missingIds,
        List<Guid>? poolIds)
    {
        if (plan.PlaylistTrackIds is not { Count: > 0 })
        {
            return;
        }

        foreach (Guid id in plan.PlaylistTrackIds)
        {
            poolIds?.Add(id);
            if (!state.TrackMetadataById.ContainsKey(id))
            {
                missingIds.Add(id);
            }
        }
    }

    private async Task<RoomQueueDto> DispatchMutationAsync(
        QueueMutationDispatch dispatch,
        CancellationToken cancellationToken)
    {
        await roundStore.UpdateRoundPlanConfigAsync(dispatch.RoomCode, dispatch.UpdatedSpec, cancellationToken);

        if (dispatch.ShrinkFinalizedRound is { } finalized && finalized.RoundId != Guid.Empty)
        {
            await roundStore.CompleteRoundAsync(
                dispatch.RoomCode,
                finalized.RoundId,
                finalized.CompletedAtUtc,
                finalized.PersistenceOptions,
                cancellationToken);
        }

        await broadcaster.Host(dispatch.RoomCode).RoomQueueUpdated(dispatch.UpdatedQueue);

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        if (dispatch.UpdatedSongContext is not null)
        {
            await clients.SongContextUpdated(dispatch.UpdatedSongContext);
        }

        if (dispatch.ShrinkFinalizedRound is { } summaryDispatch)
        {
            await clients.StageSummaryUpdated(summaryDispatch.Summary);
            if (summaryDispatch.GameEnded)
            {
                await clients.GameEnded(summaryDispatch.TotalRounds, summaryDispatch.Top15);
            }
        }

        return dispatch.UpdatedQueue;
    }
}
