using Microsoft.Extensions.Logging;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Pure summary-phase grain tick evaluator for Stage reveal holds, auto-advance dispatch, and retry reset.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Pure summary auto-advance grain tick evaluator")]
internal static class SummaryTickDecisions
{
    public static SummaryTickOutcome EvaluateSummaryTick(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        ILogger? logger = null)
    {
        if (!state.IsSummaryPhase ||
            !state.AutoAdvanceEnabled ||
            state.IsStartingRound ||
            state.IsAutoAdvancing ||
            !state.RoundSummaryEnteredAtUtc.HasValue)
        {
            return new DeferSummaryAction();
        }

        if (state.ScoreboardRevealCompleted)
        {
            DateTimeOffset holdStartedAt = state.ScoreboardRevealCompletedAtUtc ?? state.RoundSummaryEnteredAtUtc.Value;
            if ((nowUtc - holdStartedAt).TotalMilliseconds < state.SummaryDurationMs)
            {
                return new DeferSummaryAction();
            }
        }
        else
        {
            int estimatedRevealHoldMs = ScoreCalculator.ComputeScoreboardRevealHoldMs(
                state.PlayersBySessionId.Count,
                state.ScoreboardRevealIntervalMs);
            // When a Stage display is connected, hold until the Stage reports reveal completion (with a safety cap
            // in case the display tab freezes). Without Stage connected, fall back to the estimated reveal + summary hold.
            int requiredHoldMs = state.DisplayConnectionIds.Count > 0
                ? Math.Max(60_000, estimatedRevealHoldMs * 2) + state.SummaryDurationMs
                : estimatedRevealHoldMs + state.SummaryDurationMs;

            if ((nowUtc - state.RoundSummaryEnteredAtUtc.Value).TotalMilliseconds < requiredHoldMs)
            {
                return new DeferSummaryAction();
            }
        }

        int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
        bool hasMoreSongsInRound = state.CurrentSongNumber < state.GetEffectiveSongsInRound(activeRound);
        bool shouldFinishGame = !hasMoreSongsInRound && activeRound >= state.TotalRounds;
        if (!shouldFinishGame && state.HostConnectionIds.Count == 0)
        {
            state.RecordAndApplyEvent(new SummaryAutoAdvanceResetEvent(ResetSummaryTimer: true), nowUtc);
            logger?.LogDebug("Deferring auto-advance for room {RoomCode} while no host connection is active.", state.RoomCode);
            return new DeferSummaryAction();
        }

        state.RecordAndApplyEvent(new SummaryAutoAdvanceStartedEvent(), nowUtc);
        return shouldFinishGame
            ? new FinishGameSummaryAction(state.HostUserId)
            : new AdvanceRoundSummaryAction(state.HostUserId);
    }

    public static void ResetAutoAdvanceAfterFailure(RoomRuntimeState state, DateTimeOffset nowUtc) =>
        state.RecordAndApplyEvent(new SummaryAutoAdvanceResetEvent(ResetSummaryTimer: state.IsSummaryPhase), nowUtc);
}
