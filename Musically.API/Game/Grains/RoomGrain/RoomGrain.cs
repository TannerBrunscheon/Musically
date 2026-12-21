using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Queue;
using Musically.API.Game.Shared;
using Musically.API.Game.Tick;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Single-threaded Orleans room virtual actor keyed by uppercase <c>roomCode</c>.
/// Owns per-room state activation, the <c>250 ms</c> tick timer, and the <c>2 s</c> active-heartbeat timer
/// while delegating turn logic to cohesive internal Layer 3 handlers without manual per-room mutexes.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain actor entrypoint, 250ms tick & 2s heartbeat timers")]
internal sealed partial class RoomGrain(
    ActiveRoomRegistry activeRooms,
    RoomGrainLifecycleHandler lifecycle,
    RoomGrainRoundHandler rounds,
    RoomGrainPlaybackHandler playback,
    RoomGrainEdgeHandler edge,
    GameTimeProvider timeProvider,
    IRoomRuntimeObserver? runtimeObserver = null) : Grain, IRoomGrain
{
    private RoomRuntimeState? _state;
    private IGrainTimer? _tickTimer;
    private IGrainTimer? _heartbeatTimer;
    private IGrainTimer? _inactivityTimer;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        string roomCode = this.GetPrimaryKeyString();
        activeRooms.RegisterActivated(roomCode);

        if (_state is null)
        {
            RoomRuntimeState? restored = await lifecycle.TryHydrateRecoveredAsync(roomCode, cancellationToken);
            if (restored is not null)
            {
                AttachRuntimeState(restored);
            }
        }

        await base.OnActivateAsync(cancellationToken);
        SyncTimers();
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        DisposeTimers();
        runtimeObserver?.OnRoomStateDetached(this.GetPrimaryKeyString());
        activeRooms.UnregisterDeactivated(this.GetPrimaryKeyString());
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task InitializeCreatedRoomAsync(InitializeCreatedRoomRequest request)
    {
        AttachRuntimeState(lifecycle.InitializeCreatedRoom(request));
        return Task.CompletedTask;
    }

    public async Task<RoomSyncSnapshotDto> BindJoinedHostAsync(
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        bool isRecovery)
    {
        RoomRuntimeState state = await EnsureHydratedAsync();
        return lifecycle.BindJoinedHost(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            isRecovery);
    }

    public Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId) =>
        Task.FromResult(_state?.IsPlayerKicked(normalizedPlayerSessionId, userId) ?? false);

    public async Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinDirectoryResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId)
    {
        RoomRuntimeState state = await EnsureHydratedAsync();
        return lifecycle.BindJoinedPlayer(
            state,
            directoryResult,
            normalizedPlayerSessionId,
            userId,
            sanitizedName,
            connectionId);
    }

    public Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize) =>
        Task.FromResult(RoomGrainLifecycleHandler.GetRoomPlayersPage(_state, callerUserId, page, pageSize));

    public Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId) =>
        lifecycle.LinkClaimedPlayerSessionAsync(_state, normalizedPlayerSessionId, userId);

    public async Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance)
    {
        await lifecycle.FinishGameAsync(RequireState(), hostUserId, hostToken, allowAutoAdvance);
        SyncTimers();
    }

    public async Task HandleDisconnectAsync(ConnectionRole role, string? playerSessionId, string connectionId)
    {
        await lifecycle.HandleDisconnectAsync(_state, role, playerSessionId, connectionId);
        SyncTimers();
    }

    public Task<StartRoundPreparation> PrepareStartNextRoundAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance) =>
        Task.FromResult(RoomGrainRoundHandler.PrepareStartNextRound(_state, hostUserId, hostToken, allowAutoAdvance));

    public Task CancelStartingRoundAsync()
    {
        if (_state is not null) { _state.IsStartingRound = false; }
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

        return rounds.CommitStartedRoundAsync(state, hostUserId, hostToken, started, resolvedTrack, prep, SyncTimers);
    }

    public Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken) =>
        rounds.CompleteScoreboardRevealAsync(RequireState(), hostUserId, hostToken, SyncTimers);

    public Task SetStageJoinQrOverlayAsync(Guid hostUserId, string hostToken, bool showJoinQrOverlay) =>
        rounds.SetStageJoinQrOverlayAsync(RequireState(), hostUserId, hostToken, showJoinQrOverlay);

    public Task<RoomScoreboardsDto> GetRoomScoreboardsAsync() =>
        Task.FromResult(GameFlowDecisions.BuildRoomScoreboards(RequireState()));

    public Task ResetAutoAdvanceAfterFailureAsync()
    {
        if (_state is not null)
        {
            SummaryTickDecisions.ResetAutoAdvanceAfterFailure(_state, timeProvider.GetUtcNow());
            SyncTimers();
        }

        return Task.CompletedTask;
    }

    public async Task ConfirmPlaybackStartedAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.ConfirmPlaybackStartedAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTimers();
    }

    public async Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.PausePlaybackAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTimers();
    }

    public async Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        await playback.SkipCurrentSongAsync(RequireState(), hostUserId, hostToken, roundId);
        SyncTimers();
    }

    public Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        playback.SyncPlaybackTimeAsync(RequireState(), hostUserId, hostToken, roundId, audioCurrentTimeMs);

    public async Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        await playback.ResumePlaybackAsync(RequireState(), hostUserId, hostToken, roundId, audioCurrentTimeMs);
        SyncTimers();
    }

    public Task SubmitGuessAsync(string normalizedPlayerSessionId, Guid roundId, string guessText, string connectionId) =>
        playback.SubmitGuessAsync(RequireState(), normalizedPlayerSessionId, roundId, guessText, connectionId);

    public Task<bool> PassCurrentSongAsync(string normalizedPlayerSessionId, Guid roundId) =>
        Task.FromResult(playback.PassCurrentSong(RequireState(), normalizedPlayerSessionId, roundId));

    public Task<GrainTickStepResult> RunTickStepAsync()
    {
        if (_state is null)
        {
            DisposeTimers();
            return Task.FromResult(new GrainTickStepResult(false));
        }

        return rounds.RunTickStepAsync(_state, SyncTimers);
    }

    public Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(Guid hostUserId, string hostToken, bool forceRotate) =>
        edge.GetOrRotateDisplayTokenAsync(RequireState(), hostUserId, hostToken, forceRotate);

    public async Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string displayToken,
        string connectionId)
    {
        RoomRuntimeState state = await EnsureHydratedAsync();
        return await edge.JoinRoomAsDisplayAsync(state, displayToken, connectionId);
    }

    public Task<DisplayPlayersPageOutcome> TryGetStageDisplayPlayersPageAsync(string displayToken, int page, int pageSize) =>
        Task.FromResult(RoomGrainEdgeHandler.TryGetDisplayPlayersPage(_state, displayToken, page, pageSize));

    public Task<RoomOptionsDto> UpdateRoomOptionsAsync(Guid hostUserId, string hostToken, UpdateRoomOptionsInputDto options) =>
        edge.UpdateRoomOptionsAsync(RequireState(), hostUserId, hostToken, options, SyncTimers);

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
            SyncTimers);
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
            SyncTimers);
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
            SyncTimers);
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
            SyncTimers);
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
            SyncTimers);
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
            SyncTimers);
    }

    public Task EnsureHostAndUnstartedRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber) { RoomGrainEdgeHandler.EnsureHostAndUnstartedRound(RequireState(), hostUserId, hostToken, gameRoundNumber); return Task.CompletedTask; }
    public Task EnsureHostCanAddRoundAsync(Guid hostUserId, string hostToken) { RoomGrainEdgeHandler.EnsureHostCanAddRound(RequireState(), hostUserId, hostToken); return Task.CompletedTask; }
    public Task<RoomQueueDto> AddGameRoundAsync(AddGameRoundRequest request) => edge.AddGameRoundAsync(RequireState(), request, SyncTimers);
    public Task<RoomQueueDto> RemoveGameRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber) => edge.RemoveGameRoundAsync(RequireState(), hostUserId, hostToken, gameRoundNumber, SyncTimers);

    public Task<RoomQueueDto> CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest request) =>
        edge.CommitUpdatedRoundPlaylistAsync(RequireState(), request, SyncTimers);

    public async Task WakeRecoveredRoomAsync()
    {
        bool hydrated = await TryHydrateStateAsync();
        lifecycle.LogWakeRecoveryOutcome(this.GetPrimaryKeyString(), hydrated);
        SyncTimers();
    }

    public async Task PublishHeartbeatIfActiveAsync()
    {
        await lifecycle.PublishHeartbeatIfActiveAsync(_state, this.GetPrimaryKeyString());
        SyncTimers();
    }

    public async Task<bool> RunInactivityCheckAsync()
    {
        if (!await lifecycle.RunInactivityCheckAsync(_state, playback.DispatchEndRoundAsync)) { return false; }
        SyncTimers();
        return true;
    }

    public Task<GrainLiveReplayOutcome> GetLiveReplaySnapshotAsync() =>
        Task.FromResult(RoomGrainLifecycleHandler.BuildLiveReplaySnapshot(_state));

    public Task<HostRoomActivityOutcome?> GetHostRoomActivityAsync() =>
        Task.FromResult(lifecycle.GetHostRoomActivity(_state));

    private RoomRuntimeState RequireState() =>
        _state ?? throw new InvalidOperationException($"Room '{this.GetPrimaryKeyString()}' was not found.");

    private async Task<RoomRuntimeState> EnsureHydratedAsync()
    {
        await TryHydrateStateAsync();
        return RequireState();
    }

    /// <summary>
    /// [Layer 3] Single-authority hydration seam: activates state from the persisted snapshot + event tail
    /// when the grain is cold. Returns <c>false</c> when no event-backed room exists for this key.
    /// </summary>
    private async Task<bool> TryHydrateStateAsync()
    {
        if (_state is not null)
        {
            return true;
        }

        RoomRuntimeState? restored = await lifecycle.TryHydrateRecoveredAsync(this.GetPrimaryKeyString(), CancellationToken.None);
        if (restored is null)
        {
            return false;
        }

        AttachRuntimeState(restored);
        return true;
    }

    private void AttachRuntimeState(RoomRuntimeState state)
    {
        _state = state;
        runtimeObserver?.OnRoomStateAttached(state);
        SyncTimers();
    }

    private void SyncTimers()
    {
        bool shouldTick = _state is not null && (
            _state.IsPlaying ||
            (_state.IsSummaryOrFinishedPhase && !_state.ScoreboardRevealCompleted) ||
            (_state.IsSummaryPhase && _state.AutoAdvanceEnabled) ||
            _state.Raffles.ActiveDraw?.Status == RaffleDrawStatus.Spinning);
        SyncTimer(ref _tickTimer, shouldTick, TimeSpan.FromMilliseconds(250), OnGrainTickTimerAsync);
        SyncTimer(ref _heartbeatTimer, _state is { RequiresHeartbeatPersistence: true }, TimeSpan.FromSeconds(2), OnGrainHeartbeatTimerAsync);
        SyncTimer(ref _inactivityTimer, _state is { IsFinished: false }, lifecycle.TimeoutOptions.CheckInterval, OnGrainInactivityTimerAsync);

        if (_state is { Status: RoomStatus.Finished } finished &&
            finished.HostConnectionIds.Count == 0 &&
            finished.DisplayConnectionIds.Count == 0 &&
            finished.ActiveConnectedPlayerCount() == 0)
        {
            DisposeTimers();
            this.DeactivateOnIdle();
        }
    }

    private void SyncTimer(ref IGrainTimer? timer, bool shouldRun, TimeSpan interval, Func<CancellationToken, Task> callback)
    {
        if (shouldRun && timer is null)
        {
            timer = this.RegisterGrainTimer(callback, new GrainTimerCreationOptions { DueTime = interval, Period = interval, KeepAlive = true });
        }
        else if (!shouldRun && timer is not null)
        {
            timer.Dispose();
            timer = null;
        }
    }

    private void DisposeTimers()
    {
        DisposeTimer(ref _tickTimer);
        DisposeTimer(ref _heartbeatTimer);
        DisposeTimer(ref _inactivityTimer);
    }

    private static void DisposeTimer(ref IGrainTimer? timer) { timer?.Dispose(); timer = null; }

    private Task OnGrainHeartbeatTimerAsync(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.CompletedTask : PublishHeartbeatIfActiveAsync();

    private Task OnGrainInactivityTimerAsync(CancellationToken ct) =>
        ct.IsCancellationRequested ? Task.CompletedTask : RunInactivityCheckAsync();

    private async Task OnGrainTickTimerAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) { return; }

        GrainTickStepResult step = await RunTickStepAsync();
        if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
        {
            string roomCode = this.GetPrimaryKeyString();
            rounds.QueueExternalAutoAdvance(GrainFactory.GetGrain<IRoomGrain>(roomCode), roomCode, step.AutoAdvanceHostUserId, prep);
        }
    }
}
