using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Shared;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Grain-internal round progression, scoreboard reveal, tick evaluation, and off-turn auto-advance handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Orleans RoomGrain round flow & tick handler")]
internal sealed class RoomGrainRoundHandler(
    RoomBroadcaster broadcaster,
    IRoundStore roundStore,
    RoomGrainPlaybackHandler playback,
    RoomGrainLifecycleHandler lifecycle,
    GameTimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null,
    ILogger<RoomGrainRoundHandler>? logger = null)
{
    private readonly ILogger<RoomGrainRoundHandler> _logger = logger ?? NullLogger<RoomGrainRoundHandler>.Instance;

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
        syncTickTimer();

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
        await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
    }

    public async Task NotifyStageRevealCompletedAsync(RoomRuntimeState state, string displayToken)
    {
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        bool shouldBroadcast = GameFlowDecisions.DecideNotifyStageRevealCompleted(
            state,
            displayToken,
            timeProvider.GetUtcNow());
        if (shouldBroadcast)
        {
            await broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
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
            roundStore,
            providerRegistry,
            roomCode,
            hostUserId,
            prep,
            _logger));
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
            SelectedTrack selected = await roundStore.SelectNextTrackAsync(
                roomCode,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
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

            SelectedTrack resolvedTrack = selected;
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
