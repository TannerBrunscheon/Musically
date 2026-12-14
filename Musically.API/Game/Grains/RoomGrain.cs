using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Hosting;
using Musically.API.Game.Queue;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Single-threaded Orleans room virtual actor keyed by uppercase <c>roomCode</c>.
/// Owns per-room state activation and the <c>250 ms</c> grain timer while delegating turn logic
/// to cohesive internal Layer 4 handlers without manual per-room mutexes.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Orleans RoomGrain actor entrypoint & 250ms grain timer")]
internal sealed class RoomGrain(
    RoomRegistry registry,
    ActiveRoomRegistry activeRooms,
    RoomGrainLifecycleHandler lifecycle,
    RoomGrainRoundHandler rounds,
    RoomGrainPlaybackHandler playback,
    RoomGrainEdgeHandler edge,
    TimeProvider timeProvider) : Grain, IRoomGrain
{
    private RoomRuntimeState? _state;
    private IGrainTimer? _tickTimer;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        string roomCode = this.GetPrimaryKeyString();
        activeRooms.RegisterActivated(roomCode);

        // Adopt state when an existing pre-Orleans bridge collaborator already hydrated this room.
        if (_state is null && registry.Rooms.TryGetValue(roomCode, out RoomRuntimeState? existing))
        {
            _state = existing;
            await base.OnActivateAsync(cancellationToken);
            return;
        }

        if (_state is null)
        {
            RoomRuntimeState? restored = await lifecycle.TryHydrateRecoveredAsync(roomCode, cancellationToken);
            if (restored is not null)
            {
                AttachRuntimeState(restored);
            }
        }

        await base.OnActivateAsync(cancellationToken);
        SyncTickTimer();
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        DisposeTickTimer();
        activeRooms.UnregisterDeactivated(this.GetPrimaryKeyString());
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task InitializeCreatedRoomAsync(InitializeCreatedRoomRequest request)
    {
        AttachRuntimeState(lifecycle.InitializeCreatedRoom(request));
        return Task.CompletedTask;
    }

    public Task<RoomSyncSnapshotDto> BindJoinedHostAsync(
        RoomSyncSnapshotDto dbSnapshot,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        RoomMusicSourceMetadata musicSource,
        bool isRecovery)
    {
        RoomRuntimeState state = AttachFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);
        return Task.FromResult(lifecycle.BindJoinedHost(
            state,
            dbSnapshot,
            callerUserId,
            hostTokenHash,
            connectionId,
            musicSource,
            isRecovery));
    }

    public Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId) =>
        Task.FromResult(_state?.IsPlayerKicked(normalizedPlayerSessionId, userId) ?? false);

    public Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
        RoomRuntimeState state = AttachFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        return Task.FromResult(lifecycle.BindJoinedPlayer(
            state,
            directoryResult,
            normalizedPlayerSessionId,
            userId,
            sanitizedName,
            connectionId));
    }

    public Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize) =>
        Task.FromResult(RoomGrainLifecycleHandler.GetRoomPlayersPage(_state, callerUserId, page, pageSize));

    public Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId) =>
        lifecycle.LinkClaimedPlayerSessionAsync(_state, normalizedPlayerSessionId, userId);

    public async Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance)
    {
        await lifecycle.FinishGameAsync(RequireState(), hostUserId, hostToken, allowAutoAdvance);
        SyncTickTimer();
    }

    public Task HandleDisconnectAsync(ConnectionBinding binding, string connectionId) =>
        lifecycle.HandleDisconnectAsync(_state, binding, connectionId);

    public Task<StartRoundPreparation> PrepareStartNextRoundAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance) =>
        Task.FromResult(RoomGrainRoundHandler.PrepareStartNextRound(_state, hostUserId, hostToken, allowAutoAdvance));

    public Task CancelStartingRoundAsync()
    {
        if (_state is not null)
        {
            _state.IsStartingRound = false;
        }

        return Task.CompletedTask;
    }

    public Task CommitStartedRoundAsync(
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep)
    {
        RoomRuntimeState state = lifecycle.EnsureStartedState(
            _state,
            this.GetPrimaryKeyString(),
            hostUserId,
            hostToken,
            started.TotalRounds);
        AttachRuntimeState(state);

        return rounds.CommitStartedRoundAsync(state, hostUserId, hostToken, started, resolvedTrack, prep, SyncTickTimer);
    }

    public Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken) =>
        rounds.CompleteScoreboardRevealAsync(RequireState(), hostUserId, hostToken, SyncTickTimer);

    public Task NotifyStageRevealCompletedAsync(string displayToken) =>
        rounds.NotifyStageRevealCompletedAsync(RequireState(), displayToken);

    public Task<RoomScoreboardsDto> GetRoomScoreboardsAsync() =>
        Task.FromResult(GameFlowDecisions.BuildRoomScoreboards(RequireState()));

    public Task ResetAutoAdvanceAfterFailureAsync()
    {
        if (_state is not null)
        {
            SummaryTickDecisions.ResetAutoAdvanceAfterFailure(_state, timeProvider.GetUtcNow());
            SyncTickTimer();
        }

        return Task.CompletedTask;
    }

    public async Task ConfirmPlaybackStartedAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.ConfirmPlaybackStartedAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTickTimer();
    }

    public async Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.PausePlaybackAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTickTimer();
    }

    public async Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.SkipCurrentSongAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTickTimer();
    }

    public Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        playback.SyncPlaybackTimeAsync(RequireState(), hostUserId, hostToken, roundId, audioCurrentTimeMs);

    public async Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        await playback.ResumePlaybackAsync(RequireState(), hostUserId, hostToken, roundId, audioCurrentTimeMs);
        SyncTickTimer();
    }

    public Task SubmitGuessAsync(string normalizedPlayerSessionId, Guid roundId, string guessText, string connectionId) =>
        playback.SubmitGuessAsync(RequireState(), normalizedPlayerSessionId, roundId, guessText, connectionId);

    public Task<GrainTickStepResult> RunTickStepAsync()
    {
        if (_state is null)
        {
            DisposeTickTimer();
            return Task.FromResult(new GrainTickStepResult(false));
        }

        return rounds.RunTickStepAsync(_state, SyncTickTimer);
    }

    public Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(Guid hostUserId, string hostToken, bool forceRotate) =>
        edge.GetOrRotateDisplayTokenAsync(RequireState(), hostUserId, hostToken, forceRotate);

    public Task<DisplayJoinCheckOutcome> CheckDisplayJoinAsync(string displayToken) =>
        Task.FromResult(RoomGrainEdgeHandler.CheckDisplayJoin(_state, displayToken));

    public Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string displayToken,
        string connectionId,
        RoomSyncSnapshotDto? dbSnapshot = null,
        RoomMusicSourceMetadata? musicSource = null)
    {
        RoomRuntimeState state = _state ?? (dbSnapshot is not null
            ? AttachFromSnapshot(dbSnapshot, Guid.Empty, string.Empty, musicSource)
            : RequireState());
        return Task.FromResult(edge.JoinRoomAsDisplay(state, displayToken, connectionId, dbSnapshot, musicSource));
    }

    public Task<DisplayPlayersPageOutcome> TryGetDisplayPlayersPageAsync(string displayToken, int page, int pageSize) =>
        Task.FromResult(RoomGrainEdgeHandler.TryGetDisplayPlayersPage(_state, displayToken, page, pageSize));

    public Task<RoomOptionsDto> UpdateRoomOptionsAsync(Guid hostUserId, string hostToken, UpdateRoomOptionsInputDto options) =>
        edge.UpdateRoomOptionsAsync(RequireState(), hostUserId, hostToken, options, SyncTickTimer);

    public Task<ModerationRosterPageDto> GetModerationRosterAsync(
        Guid hostUserId,
        string hostToken,
        string? search,
        int page,
        int pageSize) =>
        Task.FromResult(RoomGrainEdgeHandler.GetModerationRoster(RequireState(), hostUserId, hostToken, search, page, pageSize));

    public Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason) =>
        edge.AdjustPlayerScoreAsync(RequireState(), hostUserId, hostToken, playerId, gameRoundNumber, deltaPoints, reason);

    public Task KickPlayerAsync(Guid hostUserId, string hostToken, Guid playerId, string? reason) =>
        edge.KickPlayerAsync(RequireState(), hostUserId, hostToken, playerId, reason);

    public Task<Guid[]> GetMissingQueueTrackIdsAsync(
        Guid hostUserId,
        string hostToken,
        int? gameRoundNumber,
        bool includePool,
        Guid? validatePoolTrackId = null) =>
        Task.FromResult(RoomGrainEdgeHandler.GetMissingQueueTrackIds(
            RequireState(),
            hostUserId,
            hostToken,
            gameRoundNumber,
            includePool,
            validatePoolTrackId));

    public Task<RoomQueueDto> GetUpcomingQueueAsync(
        Guid hostUserId,
        string hostToken,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null) =>
        Task.FromResult(RoomGrainEdgeHandler.GetUpcomingQueue(RequireState(), hostUserId, hostToken, prefetchedTracks));

    public Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracksAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query,
        int limit,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null) =>
        Task.FromResult(RoomGrainEdgeHandler.SearchRoundPlaylistTracks(
            RequireState(),
            hostUserId,
            hostToken,
            gameRoundNumber,
            query,
            limit,
            prefetchedTracks));

    public Task<RoomQueueDto> ReorderRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks: null,
            now => QueuePlanMutationHelper.DecideReorder(state, hostUserId, hostToken, gameRoundNumber, orderedUpcomingTrackIds, now),
            SyncTickTimer);
    }

    public Task<RoomQueueDto> ReplaceQueuedTrackAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks,
            now => QueuePlanMutationHelper.DecideReplace(state, hostUserId, hostToken, gameRoundNumber, songNumber, replacementTrackId, now),
            SyncTickTimer);
    }

    public Task<RoomQueueDto> AddTrackToRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks,
            now => QueuePlanMutationHelper.DecideAdd(state, hostUserId, hostToken, gameRoundNumber, trackId, now),
            SyncTickTimer);
    }

    public Task<RoomQueueDto> RemoveQueuedTrackAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks: null,
            now => QueuePlanMutationHelper.DecideRemove(state, hostUserId, hostToken, gameRoundNumber, songNumber, now),
            SyncTickTimer);
    }

    public Task<RoomQueueDto> SetRoundSongCountAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks,
            now => QueuePlanMutationHelper.DecideSetSongCount(state, hostUserId, hostToken, gameRoundNumber, targetSongCount, now),
            SyncTickTimer);
    }

    public Task<RoomQueueDto> ShuffleRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null)
    {
        RoomRuntimeState state = RequireState();
        return edge.ExecuteQueueMutationAsync(
            state,
            prefetchedTracks,
            now => QueuePlanMutationHelper.DecideShuffle(state, hostUserId, hostToken, gameRoundNumber, now),
            SyncTickTimer);
    }

    public Task EnsureHostAndUnstartedRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber)
    {
        RoomGrainEdgeHandler.EnsureHostAndUnstartedRound(RequireState(), hostUserId, hostToken, gameRoundNumber);
        return Task.CompletedTask;
    }

    public Task<RoomQueueDto> CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest request) =>
        edge.CommitUpdatedRoundPlaylistAsync(RequireState(), request, SyncTickTimer);

    private RoomRuntimeState RequireState() =>
        _state ?? throw new InvalidOperationException($"Room '{this.GetPrimaryKeyString()}' was not found.");

    private RoomRuntimeState AttachFromSnapshot(
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource)
    {
        RoomRuntimeState state = lifecycle.EnsureStateFromSnapshot(_state, snapshot, hostUserId, hostTokenHash, musicSource);
        if (_state is null)
        {
            AttachRuntimeState(state);
        }

        return state;
    }

    private void AttachRuntimeState(RoomRuntimeState state)
    {
        _state = state;
        registry.Rooms[state.RoomCode] = state;
        SyncTickTimer();
    }

    private void SyncTickTimer()
    {
        bool shouldTick = _state is not null &&
                          (_state.IsPlaying || (_state.IsSummaryPhase && _state.AutoAdvanceEnabled));
        if (shouldTick && _tickTimer is null)
        {
            _tickTimer = this.RegisterGrainTimer(
                OnGrainTickTimerAsync,
                new GrainTimerCreationOptions
                {
                    DueTime = TimeSpan.FromMilliseconds(250),
                    Period = TimeSpan.FromMilliseconds(250),
                    KeepAlive = true
                });
        }
        else if (!shouldTick && _tickTimer is not null)
        {
            DisposeTickTimer();
        }
    }

    private void DisposeTickTimer()
    {
        _tickTimer?.Dispose();
        _tickTimer = null;
    }

    private async Task OnGrainTickTimerAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        GrainTickStepResult step = await RunTickStepAsync();
        if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
        {
            string roomCode = this.GetPrimaryKeyString();
            rounds.QueueExternalAutoAdvance(
                GrainFactory.GetGrain<IRoomGrain>(roomCode),
                roomCode,
                step.AutoAdvanceHostUserId,
                prep);
        }
    }
}
