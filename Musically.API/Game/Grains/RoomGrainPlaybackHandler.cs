using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Playback;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Grain-internal playback synchronization, guess evaluation, and shared pause/end dispatch handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Orleans RoomGrain playback & hot-path guess handler")]
internal sealed class RoomGrainPlaybackHandler(
    RoomBroadcaster broadcaster,
    IPlaybackStateStore playbackState,
    IRoundStore roundStore,
    ISolveEventSink solveEventSink,
    GameTimeProvider timeProvider)
{
    public async Task ConfirmPlaybackStartedAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        ConfirmPlaybackDispatch dispatch = PlaybackDecisions.DecideConfirmPlaybackStarted(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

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

    public async Task PausePlaybackAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        PausePlaybackDispatch dispatch = PlaybackDecisions.DecidePausePlayback(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

        await DispatchPauseAsync(state.RoomCode, roundId, dispatch.LastKnownOffsetMs, dispatch.ElapsedMs, now);
    }

    public async Task SkipCurrentSongAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        EndRoundTickAction endAction = PlaybackDecisions.DecideSkipCurrentSong(
            state,
            hostUserId,
            hostToken,
            roundId,
            now);

        await DispatchEndRoundAsync(state, now, endAction);
    }

    public async Task SyncPlaybackTimeAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs)
    {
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

    public async Task ResumePlaybackAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        ResumePlaybackDispatch dispatch = PlaybackDecisions.DecideResumePlayback(
            state,
            hostUserId,
            hostToken,
            roundId,
            audioCurrentTimeMs,
            now);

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
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        Guid roundId,
        string guessText,
        string connectionId)
    {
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

    public async Task DispatchPauseAsync(
        string roomCode,
        Guid roundId,
        int lastKnownOffsetMs,
        int elapsedMs,
        DateTimeOffset nowUtc)
    {
        await playbackState.MarkRoundPausedAsync(roomCode, roundId, nowUtc, lastKnownOffsetMs, CancellationToken.None);
        await broadcaster.Room(roomCode).RoundPaused(roundId, elapsedMs);
    }

    public async Task DispatchEndRoundAsync(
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
}
