using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure left-fold builder converting a causal <see cref="RoomEventEnvelope"/> stream into a
/// public-safe <see cref="GameTapeReplayDto"/> with deterministically derived reveal steps.
/// Contains zero DB I/O, network calls, or wall-clock reads.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Deterministic event-log GameTapeReplayDto builder")]
public static class GameTapeReplayBuilder
{
    public const int MaxNonPlayingGapMs = GameTapeAccumulator.MaxNonPlayingGapMs;

    public static GameTapeReplayDto? Build(IEnumerable<RoomEventEnvelope> envelopes)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        List<RoomEventEnvelope> ordered = envelopes
            .Where(e => e.Payload.Value is not CharRevealedEvent)
            .OrderBy(e => e.Seq)
            .ToList();

        if (ordered.Count == 0 || ordered[0].Payload.Value is not RoomCreatedEvent)
        {
            return null;
        }

        RoomRuntimeState state = RoomEventStream.CreateInitialState(ordered[0]);
        GameTapeAccumulator acc = new(ordered[0].OccurredAtUtc);

        for (int i = 0; i < ordered.Count; i++)
        {
            RoomEventEnvelope env = ordered[i];
            FlushDueReveals(state, acc, env.OccurredAtUtc);
            RoomEventReducer.Apply(state, env);
            ProcessAppliedEnvelope(state, acc, env);
        }

        acc.CloseOpenRoundIfNeeded(state);
        if (state.SongsPlayed == 0)
        {
            return null;
        }

        IReadOnlyList<PlayerSummaryDto> finalLeaderboard = BuildLeaderboardSnapshot(state);
        return new GameTapeReplayDto(
            RoomCode: state.RoomCode,
            Status: state.Status,
            ScoringMode: state.ScoringMode,
            TotalGameRounds: state.TotalRounds,
            PlayedSongsCount: acc.Rounds.Count,
            TotalReplayDurationMs: acc.ReplayOffsetMs,
            CreatedAtUtc: state.CreatedAtUtc,
            FinishedAtUtc: acc.FinishedAtUtc,
            FinalLeaderboard: finalLeaderboard,
            Rounds: acc.Rounds,
            Events: acc.Events);
    }

    private static void FlushDueReveals(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        DateTimeOffset boundaryUtc)
    {
        if (state.Status != RoomStatus.Playing ||
            state.CurrentRound is not { } round ||
            round.Schedule is not { } schedule ||
            !state.StartedAtUtc.HasValue)
        {
            return;
        }

        RequiredTargets requiredTargets = state.Options.Matching.RequiredTargets;
        int dueElapsedMs = state.ComputeEffectiveElapsedMs(boundaryUtc);
        IReadOnlyList<RevealStep> steps = schedule.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            RevealStep step = steps[i];
            if (step.AtMs > dueElapsedMs)
            {
                break;
            }

            if ((requiredTargets == RequiredTargets.TitleOnly && step.Target == RevealTarget.Artist) ||
                (requiredTargets == RequiredTargets.ArtistOnly && step.Target == RevealTarget.Title))
            {
                continue;
            }

            if (!state.TryApplyReveal(step.Target, step.Index, step.Char))
            {
                continue;
            }

            DateTimeOffset rawRevealUtc = state.StartedAtUtc.Value.AddMilliseconds(
                step.AtMs + state.PausedDurationMs - state.DriftAdjustmentMs);
            DateTimeOffset clampedUtc = acc.ClampChronologicalUtc(rawRevealUtc, boundaryUtc);
            int offsetMs = acc.AdvanceClock(clampedUtc, isPlayingInterval: true);

            acc.AddEvent(new GameTapeEventDto(
                Sequence: acc.NextSequence(),
                ReplayOffsetMs: offsetMs,
                OccurredAtUtc: clampedUtc,
                Kind: GameTapeEventKind.CharRevealed,
                RoundId: round.RoundId,
                GameRoundNumber: round.GameRoundNumber,
                SongNumber: round.SongNumber,
                SongElapsedMs: step.AtMs,
                Reveal: new CharRevealDto(step.Index, step.Char, step.Target)));
        }
    }

    private static void ProcessAppliedEnvelope(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        RoomEventEnvelope env)
    {
        DateTimeOffset occurredUtc = acc.ClampChronologicalUtc(env.OccurredAtUtc, env.OccurredAtUtc);

        switch (env.Payload.Value)
        {
            case RoundStartedEvent started:
                HandleRoundStarted(state, acc, started, occurredUtc);
                break;

            case PlaybackStartedEvent played:
                HandlePlaybackStarted(state, acc, played, occurredUtc);
                break;

            case PlaybackPausedEvent paused:
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: true,
                    GameTapeEventKind.PlaybackPaused,
                    roundId: paused.RoundId,
                    gameRoundNumber: state.CurrentRound?.GameRoundNumber ?? state.CurrentGameRoundNumber,
                    songNumber: state.CurrentRound?.SongNumber ?? state.CurrentSongNumber,
                    songElapsedMs: paused.ElapsedMs);
                break;

            case PlaybackResumedEvent resumed:
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: false,
                    GameTapeEventKind.PlaybackResumed,
                    roundId: resumed.RoundId,
                    gameRoundNumber: state.CurrentRound?.GameRoundNumber ?? state.CurrentGameRoundNumber,
                    songNumber: state.CurrentRound?.SongNumber ?? state.CurrentSongNumber,
                    songElapsedMs: state.ComputeEffectiveElapsedMs(occurredUtc));
                break;

            case PlaybackDriftAdjustedEvent drift:
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: state.Status == RoomStatus.Playing,
                    GameTapeEventKind.PlaybackDriftAdjusted,
                    roundId: drift.RoundId,
                    gameRoundNumber: state.CurrentRound?.GameRoundNumber ?? state.CurrentGameRoundNumber,
                    songNumber: state.CurrentRound?.SongNumber ?? state.CurrentSongNumber,
                    songElapsedMs: state.ComputeEffectiveElapsedMs(occurredUtc));
                FlushDueReveals(state, acc, occurredUtc);
                break;

            case PartSolvedEvent solved:
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: state.Status == RoomStatus.Playing,
                    GameTapeEventKind.PartSolved,
                    roundId: solved.RoundId,
                    gameRoundNumber: solved.GameRoundNumber,
                    songNumber: state.CurrentRound?.SongNumber ?? state.CurrentSongNumber,
                    songElapsedMs: solved.SolveTimeMs,
                    playerId: solved.PublicPlayerId,
                    playerDisplayName: solved.DisplayName,
                    solveTarget: solved.Target,
                    solveTimeMs: solved.SolveTimeMs,
                    pointsAwarded: solved.PointsAwarded,
                    rankInRound: solved.RankInRound,
                    leaderboard: BuildLeaderboardSnapshot(state));
                break;

            case ScoreAdjustedEvent adjusted:
                string? adjustedName = state.PlayersBySessionId.TryGetValue(adjusted.TargetPlayerSessionId, out RoomPlayerState? targetPlayer)
                    ? targetPlayer.DisplayName
                    : null;
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: state.Status == RoomStatus.Playing,
                    GameTapeEventKind.ScoreAdjusted,
                    roundId: state.CurrentRound?.RoundId,
                    gameRoundNumber: adjusted.GameRoundNumber,
                    songNumber: state.CurrentRound?.SongNumber,
                    playerId: adjusted.TargetPublicPlayerId,
                    playerDisplayName: adjustedName,
                    pointsAwarded: adjusted.DeltaPoints,
                    reason: adjusted.Reason,
                    leaderboard: BuildLeaderboardSnapshot(state));
                break;

            case PlayerKickedEvent kicked:
                RecordEvent(
                    acc,
                    occurredUtc,
                    isPlayingInterval: state.Status == RoomStatus.Playing,
                    GameTapeEventKind.PlayerKicked,
                    roundId: state.CurrentRound?.RoundId,
                    gameRoundNumber: state.CurrentGameRoundNumber > 0 ? state.CurrentGameRoundNumber : null,
                    songNumber: state.CurrentSongNumber > 0 ? state.CurrentSongNumber : null,
                    playerId: kicked.TargetPublicPlayerId,
                    playerDisplayName: kicked.TargetDisplayName,
                    reason: kicked.Reason,
                    leaderboard: BuildLeaderboardSnapshot(state));
                break;

            case RoundCompletedEvent completed:
                HandleRoundCompleted(state, acc, completed, occurredUtc);
                break;

            case QueueShrunkSummaryCompletedEvent shrunk when shrunk.NextStatus == RoomStatus.Finished:
                MarkFinished(state, acc, occurredUtc, GameTapeEventKind.GameFinished, shrunk.GameRoundNumber);
                break;

            case GameFinishedEvent:
                MarkFinished(state, acc, occurredUtc, GameTapeEventKind.GameFinished, gameRoundNumber: null);
                break;
        }
    }

    private static void HandleRoundStarted(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        RoundStartedEvent started,
        DateTimeOffset occurredUtc)
    {
        if (state.CurrentRound is not { } round)
        {
            return;
        }

        acc.CloseOpenRoundIfNeeded(state);
        int offsetMs = acc.AdvanceClock(occurredUtc, isPlayingInterval: false);
        acc.OpenRound(new OpenTapeRoundBuilder(
            round.RoundId,
            round.GameRoundNumber,
            round.SongNumber,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            round.DurationMs,
            round.InitialTitleMask,
            round.InitialArtistMask,
            occurredUtc,
            offsetMs));

        acc.AddEvent(new GameTapeEventDto(
            Sequence: acc.NextSequence(),
            ReplayOffsetMs: offsetMs,
            OccurredAtUtc: occurredUtc,
            Kind: GameTapeEventKind.RoundStarted,
            RoundId: started.RoundId,
            GameRoundNumber: started.GameRoundNumber,
            SongNumber: started.SongNumber));
    }

    private static void HandlePlaybackStarted(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        PlaybackStartedEvent played,
        DateTimeOffset occurredUtc)
    {
        if (acc.ActiveRound is { } openRound && openRound.RoundId == played.RoundId)
        {
            openRound.PlaybackStartedAtUtc = occurredUtc;
        }

        RecordEvent(
            acc,
            occurredUtc,
            isPlayingInterval: false,
            GameTapeEventKind.PlaybackStarted,
            roundId: played.RoundId,
            gameRoundNumber: state.CurrentRound?.GameRoundNumber ?? state.CurrentGameRoundNumber,
            songNumber: state.CurrentRound?.SongNumber ?? state.CurrentSongNumber,
            songElapsedMs: 0);
    }

    private static void HandleRoundCompleted(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        RoundCompletedEvent completed,
        DateTimeOffset occurredUtc)
    {
        bool wasPlayingInterval = acc.ActiveRound is { PlaybackStartedAtUtc: not null };
        int? songElapsedMs = state.CurrentRound is not null ? state.ComputeEffectiveElapsedMs(occurredUtc) : null;
        IReadOnlyList<PlayerSummaryDto> leaderboard = BuildLeaderboardSnapshot(state);

        int offsetMs = acc.AdvanceClock(occurredUtc, isPlayingInterval: wasPlayingInterval);
        acc.CloseOpenRound(occurredUtc, offsetMs, leaderboard);

        acc.AddEvent(new GameTapeEventDto(
            Sequence: acc.NextSequence(),
            ReplayOffsetMs: offsetMs,
            OccurredAtUtc: occurredUtc,
            Kind: GameTapeEventKind.RoundCompleted,
            RoundId: completed.RoundId,
            GameRoundNumber: completed.GameRoundNumber,
            SongNumber: completed.SongNumber,
            SongElapsedMs: songElapsedMs,
            NextStatus: completed.NextStatus,
            Leaderboard: leaderboard));

        if (completed.NextStatus == RoomStatus.Finished)
        {
            acc.FinishedAtUtc ??= occurredUtc;
        }
    }

    private static void MarkFinished(
        RoomRuntimeState state,
        GameTapeAccumulator acc,
        DateTimeOffset occurredUtc,
        GameTapeEventKind kind,
        int? gameRoundNumber)
    {
        IReadOnlyList<PlayerSummaryDto> leaderboard = BuildLeaderboardSnapshot(state);
        RecordEvent(
            acc,
            occurredUtc,
            isPlayingInterval: false,
            kind,
            gameRoundNumber: gameRoundNumber,
            nextStatus: RoomStatus.Finished,
            leaderboard: leaderboard);
        acc.FinishedAtUtc ??= occurredUtc;
    }

    private static void RecordEvent(
        GameTapeAccumulator acc,
        DateTimeOffset occurredUtc,
        bool isPlayingInterval,
        GameTapeEventKind kind,
        Guid? roundId = null,
        int? gameRoundNumber = null,
        int? songNumber = null,
        int? songElapsedMs = null,
        Guid? playerId = null,
        string? playerDisplayName = null,
        RevealTarget? solveTarget = null,
        int? solveTimeMs = null,
        int? pointsAwarded = null,
        int? rankInRound = null,
        RoomStatus? nextStatus = null,
        string? reason = null,
        IReadOnlyList<PlayerSummaryDto>? leaderboard = null)
    {
        int offsetMs = acc.AdvanceClock(occurredUtc, isPlayingInterval);
        acc.AddEvent(new GameTapeEventDto(
            Sequence: acc.NextSequence(),
            ReplayOffsetMs: offsetMs,
            OccurredAtUtc: occurredUtc,
            Kind: kind,
            RoundId: roundId,
            GameRoundNumber: gameRoundNumber,
            SongNumber: songNumber,
            SongElapsedMs: songElapsedMs,
            PlayerId: playerId,
            PlayerDisplayName: playerDisplayName,
            SolveTarget: solveTarget,
            SolveTimeMs: solveTimeMs,
            PointsAwarded: pointsAwarded,
            RankInRound: rankInRound,
            NextStatus: nextStatus,
            Reason: reason,
            Leaderboard: leaderboard));
    }

    private static IReadOnlyList<PlayerSummaryDto> BuildLeaderboardSnapshot(RoomRuntimeState state) =>
        state.BuildFullGameLeaderboard(Math.Max(0, state.CurrentGameRoundNumber));
}
