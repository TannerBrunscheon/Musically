using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Guessing;

/// <summary>
/// [Layer 2] Pure guess outcome produced inside a room grain turn (event stream emits <see cref="PartSolvedEvent"/> asynchronously).
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record GuessDecisionResult(GuessOutcome Outcome);

/// <summary>
/// [Layer 2] Pure hot-path guess evaluator checking duplicate solves, cooldowns, and fuzzy title/artist matches.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure hot-path guess evaluator")]
internal static class GuessEvaluationDecisions
{
    public static GuessDecisionResult EvaluateGuess(
        RoomRuntimeState state,
        string normalizedSid,
        Guid roundId,
        string guessText,
        DateTimeOffset nowUtc)
    {
        RoomRoundConfig? round = state.CurrentRound;
        if (round is null || round.RoundId != roundId)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("RoundMismatch"));
        }

        if (state.IsPaused)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("RoomPaused"));
        }

        if (!state.IsPlaying)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("RoundNotPlaying"));
        }

        if (!state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("PlayerNotInRoom"));
        }

        if (state.HasPlayerSolvedBoth(normalizedSid))
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolved"));
        }

        int remainingCooldown = state.GetRemainingWrongGuessCooldownMs(normalizedSid, nowUtc);
        if (remainingCooldown > 0)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("Cooldown", remainingCooldown));
        }

        bool solvedTitle = state.SolvedTitlePlayers.ContainsKey(normalizedSid);
        bool solvedArtist = state.SolvedArtistPlayers.ContainsKey(normalizedSid);
        bool matchesTitle = GuessMatcher.IsMatch(guessText, round.CleanTitle);
        bool matchesArtist = GuessMatcher.IsArtistMatch(guessText, round.ArtistName);

        RevealTarget matchedTarget;
        if (!solvedTitle && matchesTitle)
        {
            matchedTarget = RevealTarget.Title;
        }
        else if (!solvedArtist && matchesArtist)
        {
            matchedTarget = RevealTarget.Artist;
        }
        else if (solvedTitle && matchesTitle)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolvedTitle"));
        }
        else if (solvedArtist && matchesArtist)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolvedArtist"));
        }
        else
        {
            int penalty = Math.Max(0, state.Options.Scoring.WrongGuessPenalty);
            state.RecordAndApplyEvent(
                new GuessRejectedEvent(round.RoundId, normalizedSid, "WrongGuess", RoomRuntimeState.WrongGuessCooldownMs, penalty),
                nowUtc);
            return new GuessDecisionResult(new GuessRejectedOutcome("WrongGuess", RoomRuntimeState.WrongGuessCooldownMs));
        }

        int solveTimeMs = state.ComputeEffectiveElapsedMs(nowUtc);
        int pointsAwarded = ScoreCalculator.CalculatePartPoints(
            solveTimeMs,
            round.DurationMs,
            matchedTarget,
            state.Options.Scoring,
            state.Options.Matching.RequiredTargets);

        Dictionary<string, RoundSolveRecord> targetSolves = matchedTarget == RevealTarget.Artist
            ? state.SolvedArtistPlayers
            : state.SolvedTitlePlayers;

        int rankInRound = targetSolves.Count + 1;
        Guid publicPlayerId = player.PublicPlayerId;
        string displayName = player.DisplayName;
        bool fullySolved = matchedTarget == RevealTarget.Title ? solvedArtist : solvedTitle;

        state.RecordAndApplyEvent(
            new PartSolvedEvent(
                round.RoundId,
                round.GameRoundNumber,
                normalizedSid,
                publicPlayerId,
                player.UserId,
                displayName,
                matchedTarget,
                solveTimeMs,
                pointsAwarded,
                rankInRound),
            nowUtc);

        int totalScore = player.TotalScore;

        GuessAcceptedOutcome accepted = new(
            matchedTarget,
            pointsAwarded,
            totalScore,
            rankInRound,
            publicPlayerId,
            displayName,
            solveTimeMs,
            fullySolved);

        return new GuessDecisionResult(accepted);
    }
}
