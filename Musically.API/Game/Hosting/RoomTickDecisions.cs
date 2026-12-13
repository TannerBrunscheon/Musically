using Musically.API.Contracts;
using Musically.API.Game.Flow;

namespace Musically.API.Game.Hosting;

internal static class RoomTickDecisions
{
    public static RoomTickOutcome EvaluateRoomTick(RoomRuntimeState state, DateTimeOffset nowUtc)
    {
        RoomRoundConfig? round = state.CurrentRound;
        if (!state.IsPlaying || round is null || !state.StartedAtUtc.HasValue)
        {
            return new NoTickAction();
        }

        int elapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);

        if (state.EndSongEarlyEnabled && !state.RoundEndDispatched && state.HaveAllActivePlayersSolved())
        {
            return GameFlowDecisions.TransitionToRoundSummary(state, round, nowUtc);
        }

        bool hostDisconnectExpired = state.HostDisconnectedAtUtc.HasValue &&
            (nowUtc - state.HostDisconnectedAtUtc.Value).TotalMilliseconds >= RoomRuntimeState.HostDisconnectGraceMs;

        DateTimeOffset heartbeatRef = state.LastHostHeartbeatUtc ?? state.StartedAtUtc.Value;
        bool heartbeatExpired = (nowUtc - heartbeatRef).TotalMilliseconds > RoomRuntimeState.HostHeartbeatTimeoutMs;

        if (hostDisconnectExpired || heartbeatExpired)
        {
            int previousOffset = state.LastKnownAudioOffsetMs;
            state.PausePlayback(previousOffset, nowUtc);
            return new PauseRoundTickAction(round.RoundId, elapsedMs, previousOffset);
        }

        if (!state.RoundEndDispatched && elapsedMs >= round.DurationMs)
        {
            return GameFlowDecisions.TransitionToRoundSummary(state, round, nowUtc);
        }

        List<CharRevealDto>? pendingReveals = null;
        IReadOnlyList<RevealStep> steps = round.Schedule.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            RevealStep step = steps[i];
            if (step.AtMs > elapsedMs)
            {
                break;
            }

            if (state.TryApplyReveal(step.Target, step.Index, step.Char))
            {
                pendingReveals ??= [];
                pendingReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
            }
        }

        return pendingReveals is { Count: > 0 }
            ? new RevealCharactersTickAction(round.RoundId, pendingReveals)
            : new NoTickAction();
    }
}
