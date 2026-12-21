using Microsoft.Extensions.Logging;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Tick;

/// <summary>
/// [Layer 2] Reveal step tick outcome emitted by <see cref="SummaryTickDecisions.EvaluateRevealStepTick"/>.
/// </summary>
[EngineLayer(EngineTier.Feature, "Reveal step tick decision outcome")]
internal abstract record RevealStepTickOutcome;

[EngineLayer(EngineTier.Feature, "Reveal step tick no-op outcome")]
internal sealed record NoRevealStepChange : RevealStepTickOutcome;

[EngineLayer(EngineTier.Feature, "Reveal step tick advanced outcome")]
internal sealed record RevealStepAdvancedAction(
    int RevealedStepIndex,
    int TotalRevealSteps,
    bool Completed) : RevealStepTickOutcome;

/// <summary>
/// [Layer 2] Pure summary-phase grain tick evaluator for server-driven reveal steps, auto-advance dispatch, and retry reset.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure summary auto-advance grain tick evaluator")]
internal static class SummaryTickDecisions
{
    public static RevealStepTickOutcome EvaluateRevealStepTick(
        RoomRuntimeState state,
        DateTimeOffset nowUtc)
    {
        if (!state.IsSummaryOrFinishedPhase || state.ScoreboardRevealCompleted)
        {
            return new NoRevealStepChange();
        }

        int totalSteps = state.TotalRevealSteps > 0
            ? state.TotalRevealSteps
            : ScoreCalculator.ComputeScoreboardRevealStepCount(state.PlayersBySessionId.Count);

        if (totalSteps <= 1 || state.ScoreboardRevealIntervalMs <= 0)
        {
            state.RecordAndApplyEvent(new ScoreboardRevealStepAdvancedEvent(totalSteps, totalSteps), nowUtc);
            return new RevealStepAdvancedAction(totalSteps, totalSteps, Completed: true);
        }

        DateTimeOffset lastStepAt = state.LastRevealStepAdvancedAtUtc ?? state.RoundSummaryEnteredAtUtc ?? nowUtc;
        if ((nowUtc - lastStepAt).TotalMilliseconds < state.ScoreboardRevealIntervalMs)
        {
            return new NoRevealStepChange();
        }

        int nextStep = Math.Min(totalSteps, Math.Max(1, state.RevealedStepIndex) + 1);
        bool completed = nextStep >= totalSteps;
        state.RecordAndApplyEvent(new ScoreboardRevealStepAdvancedEvent(nextStep, totalSteps), nowUtc);
        return new RevealStepAdvancedAction(nextStep, totalSteps, completed);
    }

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

        if (!state.ScoreboardRevealCompleted || state.Raffles.IsDrawBlockingAutoAdvance)
        {
            return new DeferSummaryAction();
        }

        DateTimeOffset holdStartedAt = state.ScoreboardRevealCompletedAtUtc ?? state.RoundSummaryEnteredAtUtc.Value;
        if ((nowUtc - holdStartedAt).TotalMilliseconds < state.SummaryDurationMs)
        {
            return new DeferSummaryAction();
        }

        int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
        bool hasMoreSongsInRound = state.CurrentSongNumber < state.GetEffectiveSongsInRound(activeRound);
        bool shouldFinishGame = state.Status == RoomStatus.RoundSummary && !hasMoreSongsInRound && activeRound >= state.TotalRounds;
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
