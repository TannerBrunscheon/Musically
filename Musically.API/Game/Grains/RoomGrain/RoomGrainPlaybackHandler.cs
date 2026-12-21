using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Playback;
using Musically.API.Game.Shared;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal playback synchronization, guess evaluation, and shared pause/end dispatch handler for <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain playback & hot-path guess handler")]
internal sealed class RoomGrainPlaybackHandler(
    RoomBroadcaster broadcaster,
    ActiveRoomRegistry activeRooms,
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

        IGameClient clients = broadcaster.Room(state.RoomCode);
        await clients.RoundStarted(
            roundId,
            dispatch.RoundNumber,
            dispatch.TotalRounds,
            dispatch.InitialTitleMask,
            dispatch.InitialArtistMask,
            dispatch.DurationMs);
        await clients.SongContextUpdated(dispatch.SongContext);
        await clients.RoundThemeUpdated(state.Theme.BuildRoundThemeStateDto(state, state.CurrentGameRoundNumber));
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

    public Task SyncPlaybackTimeAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs)
    {
        _ = PlaybackDecisions.DecideSyncPlaybackTime(
            state,
            hostUserId,
            hostToken,
            roundId,
            audioCurrentTimeMs,
            timeProvider.GetUtcNow());

        return Task.CompletedTask;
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

        await broadcaster.Room(state.RoomCode).RoundResumed(roundId, dispatch.ElapsedMs);
    }

    public async Task SubmitGuessAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        Guid roundId,
        string guessText,
        string connectionId)
    {
        string normalizedSid = RoomDomainRules.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);
        IGameClient targetCaller = broadcaster.Client(connectionId);

        GuessDecisionResult result = GuessEvaluationDecisions.EvaluateGuess(
            state,
            normalizedSid,
            roundId,
            guessText,
            timeProvider.GetUtcNow());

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

    public bool PassCurrentSong(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        Guid roundId)
    {
        string normalizedSid = RoomDomainRules.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);
        return GuessEvaluationDecisions.DecidePassCurrentSong(
            state,
            normalizedSid,
            roundId,
            timeProvider.GetUtcNow());
    }

    public Task DispatchPauseAsync(
        string roomCode,
        Guid roundId,
        int lastKnownOffsetMs,
        int elapsedMs,
        DateTimeOffset nowUtc)
    {
        _ = lastKnownOffsetMs;
        _ = nowUtc;
        return broadcaster.Room(roomCode).RoundPaused(roundId, elapsedMs);
    }

    public async Task DispatchEndRoundAsync(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        EndRoundTickAction end)
    {
        _ = nowUtc;

        IGameClient clients = broadcaster.Room(state.RoomCode);
        await clients.StageSummaryUpdated(end.Summary);
        await clients.RoundThemeUpdated(state.Theme.BuildRoundThemeStateDto(state, state.CurrentGameRoundNumber));
        if (end.IsGameFinished)
        {
            IReadOnlyList<PlayerSummaryDto> finalLeaderboard = state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries);
            await clients.GameEnded(end.TotalRounds, finalLeaderboard);
            if (activeRooms.EventSink is not null)
            {
                await activeRooms.EventSink.DrainAsync(CancellationToken.None);
            }
        }

        IGameClient host = broadcaster.Host(state.RoomCode);
        await host.HostUpNextUpdated(state.BuildHostUpNextSong());
        if (state.RoundPlans.Count > 0)
        {
            await host.RoomQueueUpdated(state.BuildRoomQueue());
        }

        await RoomGrainRaffleHandler.BroadcastMintedTicketsAsync(broadcaster, state, end.MintedRaffleTickets);
    }
}
