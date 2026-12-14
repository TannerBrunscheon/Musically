using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Hosting;
using Musically.API.Game.Playback;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

public sealed partial class RoomGrain
{
    public Task<StartRoundPreparation> PrepareStartNextRoundAsync(
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance)
    {
        RoomRuntimeState? state = _state;
        if (state is null)
        {
            return Task.FromResult(new StartRoundPreparation(
                NextRoundNumber: 1,
                NextGameRoundNumber: 1,
                NextSongNumber: 1,
                ProviderType: "local",
                AllowedTrackIds: null,
                PreferredTrackId: null));
        }

        return Task.FromResult(GameFlowDecisions.PrepareStartNextRound(
            state,
            hostUserId,
            hostToken,
            allowAutoAdvance));
    }

    public Task CancelStartingRoundAsync()
    {
        if (_state is not null)
        {
            _state.IsStartingRound = false;
        }

        return Task.CompletedTask;
    }

    public async Task CommitStartedRoundAsync(
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep)
    {
        RoomRuntimeState state = EnsureStartedState(hostUserId, hostToken, started.TotalRounds);
        RoomRoundConfig roundConfig = GameFlowDecisions.BuildRoundConfig(started, resolvedTrack, prep);

        if (state.HostUserId == Guid.Empty)
        {
            state.HostUserId = hostUserId;
            if (!string.IsNullOrWhiteSpace(hostToken))
            {
                state.HostTokenHash = SecurityGuards.HashHostToken(hostToken);
            }
        }

        state.RecordAndApplyEvent(
            new RoundStartedEvent(
                roundConfig.RoundId,
                roundConfig.RoundNumber,
                roundConfig.GameRoundNumber,
                roundConfig.SongNumber,
                resolvedTrack,
                roundConfig.RevealSeed),
            timeProvider.GetUtcNow());

        HostActiveSongDto? hostActiveSong = state.BuildHostActiveSong();
        RoomQueueDto? updatedQueue = state.RoundPlans.Count > 0 ? state.BuildRoomQueue() : null;
        SyncTickTimer();

        IGameClient hostClient = broadcaster.Host(state.RoomCode);
        await hostClient.LoadTrack(
            roundConfig.RoundId,
            roundConfig.ProviderType,
            roundConfig.PlaybackUri,
            roundConfig.StartOffsetMs,
            roundConfig.DurationMs);
        if (hostActiveSong is not null)
        {
            await hostClient.HostSongMetadataUpdated(hostActiveSong);
        }
        if (updatedQueue is not null)
        {
            await hostClient.RoomQueueUpdated(updatedQueue);
        }
    }

    public async Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken)
    {
        RoomRuntimeState state = RequireState();
        DateTimeOffset now = timeProvider.GetUtcNow();
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        GameFlowDecisions.DecideCompleteScoreboardReveal(state, hostUserId, hostToken, now);
        SyncTickTimer();
        await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
    }

    public async Task NotifyStageRevealCompletedAsync(string displayToken)
    {
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        RoomRuntimeState state = RequireState();
        bool shouldBroadcast = GameFlowDecisions.DecideNotifyStageRevealCompleted(
            state,
            displayToken,
            timeProvider.GetUtcNow());
        if (shouldBroadcast)
        {
            await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
        }
    }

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
        RoomRuntimeState state = RequireState();
        DateTimeOffset now = timeProvider.GetUtcNow();
        ConfirmPlaybackDispatch dispatch = PlaybackDecisions.DecideConfirmPlaybackStarted(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

        SyncTickTimer();
        await playbackState.MarkPlaybackStartedAsync(state.RoomCode, roundId, now, CancellationToken.None);

        IGameClient clients = broadcaster.Room(state.RoomCode);
        await clients.RoundStarted(
            roundId,
            dispatch.RoundNumber,
            dispatch.TotalRounds,
            dispatch.InitialTitleMask,
            dispatch.InitialArtistMask,
            dispatch.DurationMs);
        await clients.SongContextUpdated(dispatch.SongContext);
    }

    public async Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        RoomRuntimeState state = RequireState();
        DateTimeOffset now = timeProvider.GetUtcNow();
        PausePlaybackDispatch dispatch = PlaybackDecisions.DecidePausePlayback(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

        SyncTickTimer();
        await DispatchPauseAsync(state.RoomCode, roundId, dispatch.LastKnownOffsetMs, dispatch.ElapsedMs, now);
    }

    public async Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId)
    {
        RoomRuntimeState state = RequireState();
        DateTimeOffset now = timeProvider.GetUtcNow();
        EndRoundTickAction endAction = PlaybackDecisions.DecideSkipCurrentSong(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

        SyncTickTimer();
        await DispatchEndRoundAsync(state, now, endAction);
    }

    public async Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        RoomRuntimeState state = RequireState();
        SyncPlaybackDispatch? dispatch = PlaybackDecisions.DecideSyncPlaybackTime(
            state,
            hostUserId,
            hostToken,
            roundId,
            audioCurrentTimeMs,
            timeProvider.GetUtcNow());

        if (dispatch is { DriftAdjusted: true })
        {
            await playbackState.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                dispatch.DriftAdjustmentMs,
                dispatch.LastKnownAudioOffsetMs,
                CancellationToken.None);
        }
    }

    public async Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        RoomRuntimeState state = RequireState();
        DateTimeOffset now = timeProvider.GetUtcNow();
        ResumePlaybackDispatch dispatch = PlaybackDecisions.DecideResumePlayback(
            state,
            hostUserId,
            hostToken,
            roundId,
            audioCurrentTimeMs,
            now);

        SyncTickTimer();

        await playbackState.MarkRoundResumedAsync(
            state.RoomCode,
            roundId,
            dispatch.PausedDurationMs,
            dispatch.LastKnownAudioOffsetMs,
            CancellationToken.None);

        if (dispatch.DriftAdjusted)
        {
            await playbackState.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                dispatch.DriftAdjustmentMs,
                dispatch.LastKnownAudioOffsetMs,
                CancellationToken.None);
        }

        await broadcaster.Room(state.RoomCode).RoundResumed(roundId, dispatch.ElapsedMs);
    }

    public async Task SubmitGuessAsync(
        string normalizedPlayerSessionId,
        Guid roundId,
        string guessText,
        string connectionId)
    {
        RoomRuntimeState state = RequireState();
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);
        IGameClient targetCaller = broadcaster.Client(connectionId);

        GuessDecisionResult result = GuessEvaluationDecisions.EvaluateGuess(
            state,
            normalizedSid,
            roundId,
            guessText,
            timeProvider.GetUtcNow());

        if (result.SolveEvent is not null)
        {
            _ = solveEventSink.TryEnqueue(result.SolveEvent);
        }

        switch (result.Outcome)
        {
            case GuessRejectedOutcome rejected:
                await targetCaller.GuessRejected(roundId, rejected.Reason, rejected.CooldownRemainingMs);
                break;

            case GuessAcceptedOutcome accepted:
                string targetWire = accepted.Target.ToWire();
                await targetCaller.GuessAccepted(
                    roundId,
                    targetWire,
                    accepted.PointsAwarded,
                    accepted.TotalScore,
                    accepted.RankInRound,
                    accepted.FullySolved);
                await broadcaster.Host(state.RoomCode).PlayerSolvedNotification(
                    accepted.PublicPlayerId,
                    accepted.DisplayName,
                    targetWire,
                    accepted.PointsAwarded,
                    accepted.TotalScore,
                    accepted.SolveTimeMs,
                    accepted.FullySolved);
                break;
        }
    }

    public async Task<GrainTickStepResult> RunTickStepAsync()
    {
        if (_state is null)
        {
            DisposeTickTimer();
            return new GrainTickStepResult(false);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (_state.IsPlaying)
        {
            RoomTickOutcome outcome = RoomTickDecisions.EvaluateRoomTick(_state, now);
            SyncTickTimer();

            switch (outcome)
            {
                case PauseRoundTickAction pause:
                    await DispatchPauseAsync(_state.RoomCode, pause.RoundId, pause.LastKnownOffsetMs, pause.ElapsedMs, now);
                    break;
                case RevealCharactersTickAction reveal:
                    await broadcaster.BroadcastRevealChunksAsync(_state.RoomCode, reveal.RoundId, reveal.Reveals);
                    break;
                case EndRoundTickAction end:
                    await DispatchEndRoundAsync(_state, now, end);
                    break;
            }

            return new GrainTickStepResult(false);
        }

        if (_state.IsSummaryPhase && _state.AutoAdvanceEnabled)
        {
            SummaryTickOutcome summaryOutcome = SummaryTickDecisions.EvaluateSummaryTick(_state, now, _logger);
            SyncTickTimer();

            switch (summaryOutcome)
            {
                case FinishGameSummaryAction finish:
                    await FinishGameAsync(finish.HostUserId, hostToken: null, allowAutoAdvance: true);
                    return new GrainTickStepResult(false);

                case AdvanceRoundSummaryAction advance:
                    StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(
                        _state,
                        advance.HostUserId,
                        hostToken: null,
                        allowAutoAdvance: true);
                    SyncTickTimer();
                    return new GrainTickStepResult(true, advance.HostUserId, prep);
            }
        }

        SyncTickTimer();
        return new GrainTickStepResult(false);
    }

    private RoomRuntimeState RequireState() =>
        _state ?? throw new InvalidOperationException($"Room '{this.GetPrimaryKeyString()}' was not found.");

    private RoomRuntimeState EnsureStartedState(Guid hostUserId, string? hostToken, int totalRounds)
    {
        if (_state is not null)
        {
            return _state;
        }

        string code = this.GetPrimaryKeyString();
        RoomRuntimeState state = registry.Rooms.GetOrAdd(
            code,
            roomCode =>
            {
                RoomRuntimeState created = new(
                    roomCode,
                    hostUserId,
                    "Host",
                    string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
                    totalRounds);
                created.AttachEventSink(registry.EventSink);
                return created;
            });

        AttachRuntimeState(state);
        return state;
    }

    private async Task DispatchPauseAsync(
        string roomCode,
        Guid roundId,
        int lastKnownOffsetMs,
        int elapsedMs,
        DateTimeOffset nowUtc)
    {
        await playbackState.MarkRoundPausedAsync(roomCode, roundId, nowUtc, lastKnownOffsetMs, CancellationToken.None);
        await broadcaster.Room(roomCode).RoundPaused(roundId, elapsedMs);
    }

    private async Task DispatchEndRoundAsync(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        EndRoundTickAction end)
    {
        CompleteRoundPersistenceOptions persistenceOptions = new(
            end.Summary.Status,
            end.Summary.GameRoundNumber,
            end.Summary.SongNumber,
            PersistRoundSummaryScores: end.Summary.SummaryKind is SummaryKind.Round or SummaryKind.Game,
            PlayerScores: end.PlayerSnapshots);

        await roundStore.CompleteRoundAsync(state.RoomCode, end.RoundId, nowUtc, persistenceOptions, CancellationToken.None);

        IGameClient clients = broadcaster.Room(state.RoomCode);
        IReadOnlyList<PlayerSummaryDto> broadcastTop15 = end.RoundLeaderboardTop15 ?? end.Summary.PrimaryTop;
        await clients.RoundEnded(end.RoundId, end.CleanTitle, end.ArtistName, end.AlbumArtUrl, broadcastTop15);
        await clients.StageSummaryUpdated(end.Summary);
        if (end.IsGameFinished)
        {
            await clients.GameEnded(end.TotalRounds, broadcastTop15);
        }

        if (state.RoundPlans.Count > 0)
        {
            await broadcaster.Host(state.RoomCode).RoomQueueUpdated(state.BuildRoomQueue());
        }
    }

    internal static async Task ExecuteExternalAutoAdvanceAsync(
        IRoomGrain grain,
        IRoundStore roundStore,
        IMusicProviderRegistry? providerRegistry,
        string roomCode,
        Guid hostUserId,
        StartRoundPreparation prep,
        ILogger? logger)
    {
        try
        {
            StartedRoundRecord started = await roundStore.StartRoundForAutoAdvanceAsync(
                roomCode,
                hostUserId,
                prep.NextRoundNumber,
                prep.NextGameRoundNumber,
                prep.NextSongNumber,
                maskedInitial: string.Empty,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                CancellationToken.None);

            SelectedTrack resolvedTrack = started.Track;
            if (providerRegistry is not null &&
                providerRegistry.TryGetProvider(resolvedTrack.ProviderType, out IMusicProvider? activeProvider))
            {
                ResolvePlaybackOutcome outcome = await activeProvider.ResolvePlaybackAsync(resolvedTrack, CancellationToken.None);
                resolvedTrack = outcome switch
                {
                    PlaybackResolutionSuccess success => resolvedTrack with
                    {
                        ProviderType = success.Playback.ProviderType,
                        PlaybackUri = success.Playback.PlaybackUri,
                        StartOffsetMs = success.Playback.StartOffsetMs,
                        DurationMs = success.Playback.DurationMs
                    },
                    PlaybackUnavailable unavailable => throw new InvalidOperationException(unavailable.Reason)
                };
            }

            await grain.CommitStartedRoundAsync(hostUserId, hostToken: null, started, resolvedTrack, prep);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Auto-advance failed for room {RoomCode}; backing off before retry.", roomCode);
            try
            {
                await grain.CancelStartingRoundAsync();
                await grain.ResetAutoAdvanceAfterFailureAsync();
            }
            catch (Exception resetEx)
            {
                logger?.LogDebug(resetEx, "Skipped failure reset for deactivated room {RoomCode}.", roomCode);
            }
        }
    }
}
