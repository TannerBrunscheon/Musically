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
/// [Layer 2] Pure hot-path guess evaluator checking lockouts, duplicate solves, cooldowns, and rule-driven fuzzy matches.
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

        if (state.HasPlayerPassed(normalizedSid))
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("PlayerPassed"));
        }

        if (state.HasPlayerReachedMaxGuesses(normalizedSid))
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("MaxGuessesReached"));
        }

        if (state.IsPlayerDoneWithCurrentSong(normalizedSid))
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolved"));
        }

        int remainingCooldown = state.GetRemainingWrongGuessCooldownMs(normalizedSid, nowUtc);
        if (remainingCooldown > 0)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("Cooldown", remainingCooldown));
        }

        MatchingRulesDto matching = state.Options.Matching;
        bool solvedTitle = state.SolvedTitlePlayers.ContainsKey(normalizedSid);
        bool solvedArtist = state.SolvedArtistPlayers.ContainsKey(normalizedSid);
        bool allowTitle = matching.RequiredTargets is RequiredTargets.TitleAndArtist or RequiredTargets.TitleOnly or RequiredTargets.TitleOrArtist;
        bool allowArtist = matching.RequiredTargets is RequiredTargets.TitleAndArtist or RequiredTargets.ArtistOnly or RequiredTargets.TitleOrArtist;
        bool matchesTitle = allowTitle && GuessMatcher.IsMatch(guessText, round.CleanTitle, matching);
        bool matchesArtist = allowArtist && GuessMatcher.IsArtistMatch(guessText, round.ArtistName, matching);

        RevealTarget matchedTarget;
        if (allowTitle && !solvedTitle && matchesTitle)
        {
            matchedTarget = RevealTarget.Title;
        }
        else if (allowArtist && !solvedArtist && matchesArtist)
        {
            matchedTarget = RevealTarget.Artist;
        }
        else if (allowTitle && solvedTitle && matchesTitle)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolvedTitle"));
        }
        else if (allowArtist && solvedArtist && matchesArtist)
        {
            return new GuessDecisionResult(new GuessRejectedOutcome("AlreadySolvedArtist"));
        }
        else
        {
            int cooldownMs = Math.Max(0, matching.WrongGuessCooldownMs);
            int penalty = Math.Max(0, state.Options.Scoring.WrongGuessPenalty);
            state.RecordAndApplyEvent(
                new GuessRejectedEvent(round.RoundId, normalizedSid, "WrongGuess", cooldownMs, penalty),
                nowUtc);
            return new GuessDecisionResult(new GuessRejectedOutcome("WrongGuess", cooldownMs));
        }

        int solveTimeMs = state.ComputeEffectiveElapsedMs(nowUtc);
        int pointsAwarded = ScoreCalculator.CalculatePartPoints(
            solveTimeMs,
            round.DurationMs,
            matchedTarget,
            state.Options.Scoring,
            matching.RequiredTargets);

        Dictionary<string, RoundSolveRecord> targetSolves = matchedTarget == RevealTarget.Artist
            ? state.SolvedArtistPlayers
            : state.SolvedTitlePlayers;

        int rankInRound = targetSolves.Count + 1;
        Guid publicPlayerId = player.PublicPlayerId;
        string displayName = player.DisplayName;
        bool fullySolved = matching.RequiredTargets switch
        {
            RequiredTargets.TitleOnly => matchedTarget == RevealTarget.Title,
            RequiredTargets.ArtistOnly => matchedTarget == RevealTarget.Artist,
            RequiredTargets.TitleOrArtist => true,
            _ => matchedTarget == RevealTarget.Title ? solvedArtist : solvedTitle
        };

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

        GuessAcceptedOutcome accepted = new(
            matchedTarget,
            pointsAwarded,
            player.TotalScore,
            rankInRound,
            publicPlayerId,
            displayName,
            solveTimeMs,
            fullySolved);

        return new GuessDecisionResult(accepted);
    }

    public static bool DecidePassCurrentSong(
        RoomRuntimeState state,
        string normalizedSid,
        Guid roundId,
        DateTimeOffset nowUtc)
    {
        if (!state.Options.Pacing.AllowPlayerPass)
        {
            return false;
        }

        RoomRoundConfig? round = state.CurrentRound;
        if (round is null || round.RoundId != roundId || !state.IsPlaying || state.IsPaused)
        {
            return false;
        }

        if (!state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
        {
            return false;
        }

        if (state.IsPlayerDoneWithCurrentSong(normalizedSid))
        {
            return false;
        }

        state.RecordAndApplyEvent(
            new PlayerPassedEvent(round.RoundId, normalizedSid, player.PublicPlayerId, player.DisplayName),
            nowUtc);
        return true;
    }
}
