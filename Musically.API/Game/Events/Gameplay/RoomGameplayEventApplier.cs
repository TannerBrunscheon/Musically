using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure gameplay-event appliers (round start, playback, reveals, guesses, summary advance) for <see cref="RoomEventReducer"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomGameplayEventApplier
{
    public static void ApplyRoundStarted(RoomRuntimeState state, RoomEventEnvelope env, RoundStartedEvent evt)
    {
        string cleanTitle = !state.Options.Matching.StripEditionTags
            ? evt.Track.RawTitle
            : string.IsNullOrWhiteSpace(evt.Track.CleanTitle)
                ? TitleSanitizer.Sanitize(evt.Track.RawTitle)
                : evt.Track.CleanTitle;

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
            cleanTitle,
            evt.Track.ArtistName,
            evt.Track.DurationMs,
            new Random(evt.RevealSeed),
            state.Options.Reveals);

        RoomRoundConfig roundConfig = new(
            evt.RoundId,
            evt.RoundNumber,
            evt.Track.TrackId,
            evt.Track.ProviderType,
            evt.Track.PlaybackUri,
            evt.Track.RawTitle,
            cleanTitle,
            evt.Track.ArtistName,
            evt.Track.AlbumArtUrl,
            evt.Track.StartOffsetMs,
            evt.Track.DurationMs,
            evt.RevealSeed,
            schedule.InitialTitleMask,
            schedule.InitialArtistMask,
            schedule,
            evt.GameRoundNumber,
            evt.SongNumber,
            evt.Track.ReleaseYear);

        state.IsStartingRound = false;
        state.QueueRevision++;
        state.TrackMetadataById[evt.Track.TrackId] = evt.Track;

        RoomRoundPlanState? startedPlan = state.GetRoundPlan(evt.GameRoundNumber);
        if (startedPlan is not null &&
            startedPlan.QueuedTrackIds.Count >= evt.SongNumber &&
            evt.SongNumber >= 1 &&
            startedPlan.QueuedTrackIds[evt.SongNumber - 1] != evt.Track.TrackId)
        {
            startedPlan.QueuedTrackIds[evt.SongNumber - 1] = evt.Track.TrackId;
        }

        state.BeginBufferingRound(roundConfig);
        state.LastHostHeartbeatUtc = env.OccurredAtUtc;
    }

    public static void ApplyPlaybackStarted(RoomRuntimeState state, RoomEventEnvelope env, PlaybackStartedEvent evt)
    {
        _ = evt;
        state.StartPlaying(env.OccurredAtUtc);
    }

    public static void ApplyCharRevealed(RoomRuntimeState state, CharRevealedEvent evt)
    {
        for (int i = 0; i < evt.Reveals.Count; i++)
        {
            CharRevealDto reveal = evt.Reveals[i];
            state.TryApplyReveal(reveal.Target, reveal.Index, reveal.Char);
        }
    }

    public static void ApplyGuessRejected(RoomRuntimeState state, RoomEventEnvelope env, GuessRejectedEvent evt)
    {
        if (!string.Equals(evt.Reason, "WrongGuess", StringComparison.Ordinal))
        {
            return;
        }

        state.RecordWrongGuessAttempt(evt.PlayerSessionId, env.OccurredAtUtc);
        state.GuessAttemptsBySessionId[evt.PlayerSessionId] =
            state.GuessAttemptsBySessionId.GetValueOrDefault(evt.PlayerSessionId, 0) + 1;

        if (evt.PenaltyApplied > 0 && state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            player.CurrentSongScore = Math.Max(0, player.CurrentSongScore - evt.PenaltyApplied);
            player.CurrentRoundScore = Math.Max(0, player.CurrentRoundScore - evt.PenaltyApplied);
            int roundKey = Math.Max(1, state.CurrentGameRoundNumber);
            if (state.ScoringMode == ScoringMode.Absolute)
            {
                player.RoundScoresByRound[roundKey] = player.CurrentRoundScore;
                state.RecomputeAllGameScores();
            }
            else
            {
                player.TotalScore = Math.Max(0, player.TotalScore - evt.PenaltyApplied);
            }
        }
    }

    public static void ApplyPartSolved(RoomRuntimeState state, RoomEventEnvelope env, PartSolvedEvent evt)
    {
        if (!state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            return;
        }

        player.CurrentSongScore += evt.PointsAwarded;
        player.LastSongPoints = player.CurrentSongScore;
        player.CurrentRoundScore += evt.PointsAwarded;
        if (state.ScoringMode == ScoringMode.Absolute)
        {
            player.RoundScoresByRound[evt.GameRoundNumber] = player.CurrentRoundScore;
            state.RecomputeAllGameScores();
        }

        player.LastSeenUtc = env.OccurredAtUtc;

        Dictionary<string, RoundSolveRecord> targetSolves = evt.Target == RevealTarget.Artist
            ? state.SolvedArtistPlayers
            : state.SolvedTitlePlayers;

        targetSolves[evt.PlayerSessionId] = new RoundSolveRecord(
            evt.PlayerSessionId,
            evt.PublicPlayerId,
            evt.UserId,
            evt.DisplayName,
            evt.SolveTimeMs,
            evt.PointsAwarded,
            player.TotalScore,
            evt.RankInRound,
            env.OccurredAtUtc);
    }

    public static void ApplyPlayerPassed(RoomRuntimeState state, RoomEventEnvelope env, PlayerPassedEvent evt)
    {
        if (!state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            return;
        }

        state.PassedSessionIds.Add(evt.PlayerSessionId);
        player.LastSeenUtc = env.OccurredAtUtc;
    }

    public static void ApplyPlaybackPaused(RoomRuntimeState state, RoomEventEnvelope env, PlaybackPausedEvent evt) =>
        state.PausePlayback(evt.LastKnownAudioOffsetMs, env.OccurredAtUtc);

    public static void ApplyPlaybackResumed(RoomRuntimeState state, RoomEventEnvelope env, PlaybackResumedEvent evt) =>
        state.ResumePlayback(evt.PausedDeltaMs, env.OccurredAtUtc);

    public static void ApplyPlaybackDriftAdjusted(RoomRuntimeState state, RoomEventEnvelope env, PlaybackDriftAdjustedEvent evt)
    {
        state.LastKnownAudioOffsetMs = evt.AudioCurrentTimeMs;
        state.LastHostHeartbeatUtc = env.OccurredAtUtc;
        if (Math.Abs(evt.DeltaMs) > RoomRuntimeState.DriftThresholdMs)
        {
            state.DriftAdjustmentMs += evt.DeltaMs;
        }
    }

    public static void ApplyRoundCompleted(RoomRuntimeState state, RoomEventEnvelope env, RoundCompletedEvent evt)
    {
        state.PausedAtUtc = null;
        state.ScoreboardRevealCompleted = false;
        state.ScoreboardRevealCompletedAtUtc = null;
        state.IsAutoAdvancing = false;

        int activeRound = Math.Max(1, evt.GameRoundNumber);
        RoomRoundPlanState? plan = state.GetRoundPlan(activeRound);
        if (plan is not null)
        {
            plan.PlayedSongsCount = Math.Max(plan.PlayedSongsCount, evt.SongNumber);
            if (evt.NextStatus != RoomStatus.SongSummary)
            {
                plan.IsCompleted = true;
            }
        }

        SummaryKind summaryKind = evt.NextStatus switch
        {
            RoomStatus.SongSummary => SummaryKind.Song,
            RoomStatus.RoundSummary => SummaryKind.Round,
            RoomStatus.Finished => SummaryKind.Game,
            _ => throw new ArgumentOutOfRangeException(nameof(evt), evt.NextStatus, "Completed round must transition to summary or finished status.")
        };

        if (evt.NextStatus != RoomStatus.SongSummary)
        {
            TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, activeRound, evt.SongNumber);
            state.FinalizeRoundScores(activeRound, markCompleted: true);
        }
        else
        {
            TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, activeRound, evt.SongNumber);
        }

        state.CompleteActiveSong(
            evt.NextStatus,
            evt.NextStatus == RoomStatus.Finished ? null : env.OccurredAtUtc,
            evt.CountAsPlayedSong);
        state.InitializeRevealProgress(env.OccurredAtUtc);
        (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, evt.NextStatus, state.CurrentRound);
        state.LastSummaryDetails = summary;
    }

    public static void ApplyScoreboardRevealStepAdvanced(
        RoomRuntimeState state,
        RoomEventEnvelope env,
        ScoreboardRevealStepAdvancedEvent evt)
    {
        state.TotalRevealSteps = Math.Max(0, evt.TotalRevealSteps);
        state.RevealedStepIndex = Math.Clamp(evt.RevealedStepIndex, 0, Math.Max(0, evt.TotalRevealSteps));
        state.LastRevealStepAdvancedAtUtc = env.OccurredAtUtc;

        if (state.RevealedStepIndex >= state.TotalRevealSteps && !state.ScoreboardRevealCompleted)
        {
            state.ScoreboardRevealCompleted = true;
            state.ScoreboardRevealCompletedAtUtc = env.OccurredAtUtc;
        }
    }

    public static void ApplyScoreboardRevealCompleted(RoomRuntimeState state, RoomEventEnvelope env)
    {
        if (state.TotalRevealSteps <= 0)
        {
            state.TotalRevealSteps = ScoreCalculator.ComputeScoreboardRevealStepCount(state.PlayersBySessionId.Count);
        }

        state.RevealedStepIndex = state.TotalRevealSteps;
        state.LastRevealStepAdvancedAtUtc = env.OccurredAtUtc;

        if (!state.ScoreboardRevealCompleted)
        {
            state.ScoreboardRevealCompleted = true;
            state.ScoreboardRevealCompletedAtUtc = env.OccurredAtUtc;
        }
    }

    public static void ApplySummaryAutoAdvanceStarted(RoomRuntimeState state) =>
        state.IsAutoAdvancing = true;

    public static void ApplySummaryAutoAdvanceReset(RoomRuntimeState state, RoomEventEnvelope env, SummaryAutoAdvanceResetEvent evt)
    {
        state.IsAutoAdvancing = false;
        if (evt.ResetSummaryTimer && state.IsSummaryPhase)
        {
            state.RoundSummaryEnteredAtUtc = env.OccurredAtUtc;
        }
    }
}
