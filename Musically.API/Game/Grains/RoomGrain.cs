using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Hosting;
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
