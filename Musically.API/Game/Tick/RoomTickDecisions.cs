using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Tick;

/// <summary>
/// [Layer 2] Pure 250ms grain tick evaluator deciding early round end, host timeout pause, expiry, or character reveals.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure 250ms grain tick evaluator")]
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
            return RoundEndTransition.TransitionToRoundSummary(state, round, nowUtc);
        }

        bool hostDisconnectExpired = state.HostDisconnectedAtUtc.HasValue &&
            (nowUtc - state.HostDisconnectedAtUtc.Value).TotalMilliseconds >= RoomRuntimeState.HostDisconnectGraceMs;

        DateTimeOffset heartbeatRef = state.LastHostHeartbeatUtc ?? state.StartedAtUtc.Value;
        bool heartbeatExpired = (nowUtc - heartbeatRef).TotalMilliseconds > RoomRuntimeState.HostHeartbeatTimeoutMs;

        if (hostDisconnectExpired || heartbeatExpired)
        {
            int previousOffset = state.LastKnownAudioOffsetMs;
            state.RecordAndApplyEvent(new PlaybackPausedEvent(round.RoundId, elapsedMs, previousOffset), nowUtc);
            return new PauseRoundTickAction(round.RoundId, elapsedMs, previousOffset);
        }

        if (!state.RoundEndDispatched && elapsedMs >= round.DurationMs)
        {
            return RoundEndTransition.TransitionToRoundSummary(state, round, nowUtc);
        }

        RequiredTargets requiredTargets = state.Options.Matching.RequiredTargets;
        List<CharRevealDto>? pendingReveals = null;
        IReadOnlyList<RevealStep> steps = round.Schedule.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            RevealStep step = steps[i];
            if (step.AtMs > elapsedMs)
            {
                break;
            }

            if ((requiredTargets == RequiredTargets.TitleOnly && step.Target == RevealTarget.Artist) ||
                (requiredTargets == RequiredTargets.ArtistOnly && step.Target == RevealTarget.Title))
            {
                continue;
            }

            HashSet<int> revealed = step.Target == RevealTarget.Artist ? state.RevealedArtistIndices : state.RevealedIndices;
            if (!revealed.Contains(step.Index))
            {
                pendingReveals ??= [];
                pendingReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
            }
        }

        if (pendingReveals is { Count: > 0 })
        {
            state.RecordAndApplyEvent(new CharRevealedEvent(round.RoundId, pendingReveals), nowUtc);
            return new RevealCharactersTickAction(round.RoundId, pendingReveals);
        }

        return new NoTickAction();
    }
}
