using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Shared;
using Musically.API.Game.Tick;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal round progression, scoreboard reveal, tick evaluation, and off-turn auto-advance handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain round flow & tick handler")]
internal sealed class RoomGrainRoundHandler(
    RoomBroadcaster broadcaster,
    RoomGrainPlaybackHandler playback,
    RoomGrainLifecycleHandler lifecycle,
    GameTimeProvider timeProvider,
    IRoundTrackPreparationGateway? trackPrepGateway = null,
    ILogger<RoomGrainRoundHandler>? logger = null)
{
    private readonly ILogger<RoomGrainRoundHandler> _logger = logger ?? NullLogger<RoomGrainRoundHandler>.Instance;

    internal RoomBroadcaster Broadcaster => broadcaster;

    public static StartRoundPreparation PrepareStartNextRound(
        RoomRuntimeState? state,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance)
    {
        if (state is null)
        {
            return new StartRoundPreparation(
                NextRoundNumber: 1,
                NextGameRoundNumber: 1,
                NextSongNumber: 1,
                ProviderType: "local",
                AllowedTrackIds: null,
                PreferredTrackId: null);
        }

        return GameFlowDecisions.PrepareStartNextRound(
            state,
            hostUserId,
            hostToken,
            allowAutoAdvance);
    }

    public async Task CommitStartedRoundAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep,
        Action syncTickTimer)
    {
        CommitStartedRoundDispatch dispatch = GameFlowDecisions.DecideCommitStartedRound(
            state,
            hostUserId,
            hostToken,
            started,
            resolvedTrack,
            prep,
            timeProvider.GetUtcNow());

        RoomRoundConfig roundConfig = dispatch.RoundConfig;
        syncTickTimer();

        IGameClient hostClient = broadcaster.Host(state.RoomCode);
        await hostClient.LoadTrack(
            roundConfig.RoundId,
            roundConfig.ProviderType,
            roundConfig.PlaybackUri,
            roundConfig.StartOffsetMs,
            roundConfig.DurationMs);
        if (dispatch.HostActiveSong is not null)
        {
            await hostClient.HostSongMetadataUpdated(dispatch.HostActiveSong);
        }
        await hostClient.HostUpNextUpdated(dispatch.HostUpNextSong);
        if (dispatch.UpdatedQueue is not null)
        {
            await hostClient.RoomQueueUpdated(dispatch.UpdatedQueue);
        }
    }

    public async Task CompleteScoreboardRevealAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Action syncTickTimer)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        GameFlowDecisions.DecideCompleteScoreboardReveal(state, hostUserId, hostToken, now);
        syncTickTimer();
        IGameClient room = broadcaster.Room(state.RoomCode);
        await room.ScoreboardStepUpdated(state.RevealedStepIndex, state.TotalRevealSteps);
        await room.ScoreboardRevealCompleted();
    }

    public async Task SetStageJoinQrOverlayAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        bool showJoinQrOverlay)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (GameFlowDecisions.DecideSetStageJoinQrOverlay(state, hostUserId, hostToken, showJoinQrOverlay, now))
        {
            await broadcaster.Room(state.RoomCode).StageJoinQrOverlayUpdated(state.ShowJoinQrOverlay);
        }
    }

    public async Task<GrainTickStepResult> RunTickStepAsync(RoomRuntimeState state, Action syncTickTimer)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (state.IsPlaying)
        {
            RoomTickOutcome outcome = RoomTickDecisions.EvaluateRoomTick(state, now);
            syncTickTimer();

            switch (outcome)
            {
                case PauseRoundTickAction pause:
                    await playback.DispatchPauseAsync(state.RoomCode, pause.RoundId, pause.LastKnownOffsetMs, pause.ElapsedMs, now);
                    break;
                case RevealCharactersTickAction reveal:
                    await broadcaster.BroadcastRevealChunksAsync(state.RoomCode, reveal.RoundId, reveal.Reveals);
                    break;
                case EndRoundTickAction end:
                    await playback.DispatchEndRoundAsync(state, now, end);
                    break;
            }

            return new GrainTickStepResult(false);
        }

        if (state.IsSummaryOrFinishedPhase && state.Raffles.ActiveDraw?.Status == RaffleDrawStatus.Spinning)
        {
            RoomGrainRaffleHandler raffleHandler = new(broadcaster, timeProvider);
            await raffleHandler.TryAdvanceSpinTickAsync(state, now, syncTickTimer);
        }

        if (state.IsSummaryOrFinishedPhase && !state.ScoreboardRevealCompleted)
        {
            RevealStepTickOutcome revealOutcome = SummaryTickDecisions.EvaluateRevealStepTick(state, now);
            syncTickTimer();
            if (revealOutcome is RevealStepAdvancedAction step)
            {
                IGameClient room = broadcaster.Room(state.RoomCode);
                await room.ScoreboardStepUpdated(step.RevealedStepIndex, step.TotalRevealSteps);
                if (step.Completed)
                {
                    await room.ScoreboardRevealCompleted();
                }
            }
        }

        if (state.IsSummaryPhase && state.AutoAdvanceEnabled)
        {
            SummaryTickOutcome summaryOutcome = SummaryTickDecisions.EvaluateSummaryTick(state, now, _logger);
            syncTickTimer();

            switch (summaryOutcome)
            {
                case FinishGameSummaryAction finish:
                    await lifecycle.FinishGameAsync(state, finish.HostUserId, hostToken: null, allowAutoAdvance: true);
                    syncTickTimer();
                    return new GrainTickStepResult(false);

                case AdvanceRoundSummaryAction advance:
                    StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(
                        state,
                        advance.HostUserId,
                        hostToken: null,
                        allowAutoAdvance: true);
                    syncTickTimer();
                    return new GrainTickStepResult(true, advance.HostUserId, prep);
            }
        }

        syncTickTimer();
        return new GrainTickStepResult(false);
    }

    public void QueueExternalAutoAdvance(IRoomGrain grainRef, string roomCode, Guid hostUserId, StartRoundPreparation prep)
    {
        // Yield outside the grain turn so round DB start and external provider resolution never re-enter or stall this turn.
        _ = Task.Run(() => ExecuteExternalAutoAdvanceAsync(
            grainRef,
            trackPrepGateway,
            roomCode,
            hostUserId,
            prep,
            _logger));
    }

    internal static async Task ExecuteExternalAutoAdvanceAsync(
        IRoomGrain grain,
        IRoundTrackPreparationGateway? trackPrepGateway,
        string roomCode,
        Guid hostUserId,
        StartRoundPreparation prep,
        ILogger? logger)
    {
        try
        {
            if (trackPrepGateway is null)
            {
                throw new InvalidOperationException("IRoundTrackPreparationGateway is not registered for auto-advance.");
            }

            (SelectedTrack selected, SelectedTrack resolvedTrack) = await trackPrepGateway.PrepareNextTrackAsync(
                roomCode,
                prep,
                CancellationToken.None);

            StartedRoundRecord started = new(
                Guid.NewGuid(),
                roomCode,
                prep.NextRoundNumber,
                TotalRounds: 1,
                RandomNumberGenerator.GetInt32(1, int.MaxValue),
                MaskedInitial: string.Empty,
                selected,
                prep.NextGameRoundNumber,
                prep.NextSongNumber);

            await grain.CommitStartedRoundAsync(hostUserId, hostToken: null, started, resolvedTrack, prep);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Auto-advance failed for room {RoomCode}; backing off before retry.", roomCode);
            try
            {
                await grain.CancelStartingRoundAsync(prep.StartGeneration);
                await grain.ResetAutoAdvanceAfterFailureAsync();
            }
            catch (Exception resetEx)
            {
                logger?.LogDebug(resetEx, "Skipped failure reset for deactivated room {RoomCode}.", roomCode);
            }
        }
    }
}
