using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Simulation;

internal sealed class SimulationInvariantException(int seed, int step, string message)
    : Exception($"Simulation invariant failed [Seed={seed}, Step={step}]: {message}");

internal readonly record struct StepPreSnapshot(
    RoomStatus Status,
    long LastSeq,
    Guid? ActiveRoundId,
    int[] RevealedTitleIndices,
    int[] RevealedArtistIndices);

internal static class RoomInvariantChecker
{
    public static StepPreSnapshot Capture(RoomRuntimeState state) =>
        new(
            state.Status,
            state.EventStream.LastSeq,
            state.CurrentRound?.RoundId,
            state.CurrentRound is not null ? [.. state.RevealedIndices] : [],
            state.CurrentRound is not null ? [.. state.RevealedArtistIndices] : []);

    public static void AssertStepInvariants(
        RoomRuntimeState state,
        in StepPreSnapshot before,
        DateTimeOffset nowUtc,
        bool checkTickScheduleParity,
        int seed,
        int step)
    {
        // 1. State machine transition legality
        if (state.Status != before.Status && !RoomStateMachine.CanTransition(before.Status, state.Status))
        {
            throw new SimulationInvariantException(
                seed,
                step,
                $"Illegal FSM transition {before.Status} -> {state.Status}.");
        }

        // 2. Monotonic contiguous event sequence numbers
        IReadOnlyList<RoomEventEnvelope> envelopes = state.EventStream.Envelopes;
        if (state.EventStream.LastSeq < before.LastSeq || envelopes.Count != state.EventStream.LastSeq)
        {
            throw new SimulationInvariantException(
                seed,
                step,
                $"Non-contiguous event stream: count={envelopes.Count}, lastSeq={state.EventStream.LastSeq}, prevSeq={before.LastSeq}.");
        }

        if (envelopes.Count > 0 && envelopes[^1].Seq != envelopes.Count)
        {
            throw new SimulationInvariantException(
                seed,
                step,
                $"Last envelope Seq={envelopes[^1].Seq} != Count={envelopes.Count}.");
        }

        // 3. Monotone & bounded character reveals (never un-reveal during active song even under backward drift)
        if (state.CurrentRound is { } round)
        {
            string titleMask = state.GetCurrentTitleMask()!;
            string artistMask = state.GetCurrentArtistMask()!;

            foreach (int idx in state.RevealedIndices)
            {
                if (idx < 0 || idx >= titleMask.Length)
                {
                    throw new SimulationInvariantException(seed, step, $"Out-of-bounds title reveal index {idx} (len={titleMask.Length}).");
                }
            }

            foreach (int idx in state.RevealedArtistIndices)
            {
                if (idx < 0 || idx >= artistMask.Length)
                {
                    throw new SimulationInvariantException(seed, step, $"Out-of-bounds artist reveal index {idx} (len={artistMask.Length}).");
                }
            }

            if (before.ActiveRoundId == round.RoundId)
            {
                foreach (int prevTitleIdx in before.RevealedTitleIndices)
                {
                    if (!state.RevealedIndices.Contains(prevTitleIdx))
                    {
                        throw new SimulationInvariantException(
                            seed,
                            step,
                            $"Title reveal index {prevTitleIdx} disappeared on same round {round.RoundId} (status {before.Status} -> {state.Status}).");
                    }
                }

                foreach (int prevArtistIdx in before.RevealedArtistIndices)
                {
                    if (!state.RevealedArtistIndices.Contains(prevArtistIdx))
                    {
                        throw new SimulationInvariantException(
                            seed,
                            step,
                            $"Artist reveal index {prevArtistIdx} disappeared on same round {round.RoundId} (status {before.Status} -> {state.Status}).");
                    }
                }
            }

            if (checkTickScheduleParity && state.IsPlaying && state.StartedAtUtc.HasValue)
            {
                int elapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);
                foreach (RevealStep s in round.Schedule.Steps)
                {
                    if (s.AtMs > elapsedMs)
                    {
                        break;
                    }

                    HashSet<int> set = s.Target == RevealTarget.Artist ? state.RevealedArtistIndices : state.RevealedIndices;
                    if (!set.Contains(s.Index))
                    {
                        throw new SimulationInvariantException(
                            seed,
                            step,
                            $"Schedule step ({s.Target}, idx={s.Index}, atMs={s.AtMs}) missing at effectiveElapsedMs={elapsedMs}.");
                    }
                }
            }
        }

        // 4. Score non-negativity & Relative normalization ceiling + Kicked player exclusion
        foreach ((string sid, RoomPlayerState player) in state.PlayersBySessionId)
        {
            if (state.KickedSessionIds.Contains(sid) ||
                (player.UserId.HasValue && state.KickedUserIds.Contains(player.UserId.Value)))
            {
                throw new SimulationInvariantException(seed, step, $"Kicked player '{sid}' still present in PlayersBySessionId.");
            }

            if (player.TotalScore < 0 || player.CurrentRoundScore < 0 || player.CurrentSongScore < 0)
            {
                throw new SimulationInvariantException(
                    seed,
                    step,
                    $"Negative score detected for '{sid}': total={player.TotalScore}, round={player.CurrentRoundScore}, song={player.CurrentSongScore}.");
            }

            foreach ((int rNum, int rScore) in player.RoundScoresByRound)
            {
                if (rScore < 0)
                {
                    throw new SimulationInvariantException(seed, step, $"Negative RoundScoresByRound[{rNum}]={rScore} for '{sid}'.");
                }
            }

            int maxRelativeTotal = state.TotalRounds * state.Options.Scoring.RelativeRoundTargetPoints;
            if (state.ScoringMode == ScoringMode.Relative && player.TotalScore > maxRelativeTotal)
            {
                throw new SimulationInvariantException(
                    seed,
                    step,
                    $"Relative TotalScore={player.TotalScore} exceeds max possible {maxRelativeTotal} for '{sid}'.");
            }
        }

        foreach (string solvedSid in state.SolvedTitlePlayers.Keys.Concat(state.SolvedArtistPlayers.Keys))
        {
            if (state.KickedSessionIds.Contains(solvedSid))
            {
                throw new SimulationInvariantException(seed, step, $"Kicked player '{solvedSid}' leaked into solved dictionary.");
            }
        }

        // 5. Queue plan consistency
        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            if (plan.QueuedTrackIds.Count != plan.EffectiveSongsCount ||
                plan.EffectiveSongsCount < 1 ||
                plan.EffectiveSongsCount > RoomDomainRules.MaxSongsPerRound)
            {
                throw new SimulationInvariantException(
                    seed,
                    step,
                    $"Invalid queue counts on round {plan.GameRoundNumber}: queued={plan.QueuedTrackIds.Count}, effective={plan.EffectiveSongsCount}.");
            }
        }
    }

    public static void AssertFullReplayParity(RoomRuntimeState live, RoomRuntimeState replayed, int seed, int step)
    {
        if (live.Status != replayed.Status ||
            live.CurrentRoundNumber != replayed.CurrentRoundNumber ||
            live.CurrentGameRoundNumber != replayed.CurrentGameRoundNumber ||
            live.CurrentSongNumber != replayed.CurrentSongNumber ||
            live.CurrentRound?.RoundId != replayed.CurrentRound?.RoundId ||
            live.GetCurrentTitleMask() != replayed.GetCurrentTitleMask() ||
            live.GetCurrentArtistMask() != replayed.GetCurrentArtistMask() ||
            live.DriftAdjustmentMs != replayed.DriftAdjustmentMs ||
            live.PausedDurationMs != replayed.PausedDurationMs ||
            live.AutoAdvanceEnabled != replayed.AutoAdvanceEnabled ||
            live.EndSongEarlyEnabled != replayed.EndSongEarlyEnabled ||
            live.SummaryDurationMs != replayed.SummaryDurationMs ||
            live.ScoreboardRevealIntervalMs != replayed.ScoreboardRevealIntervalMs ||
            live.PlayersBySessionId.Count != replayed.PlayersBySessionId.Count ||
            live.KickedSessionIds.Count != replayed.KickedSessionIds.Count)
        {
            throw new SimulationInvariantException(
                seed,
                step,
                $"Live-vs-Replay mismatch: live=({live.Status}, r={live.CurrentGameRoundNumber}, s={live.CurrentSongNumber}, players={live.PlayersBySessionId.Count}) vs replayed=({replayed.Status}, r={replayed.CurrentGameRoundNumber}, s={replayed.CurrentSongNumber}, players={replayed.PlayersBySessionId.Count}).");
        }

        foreach ((string sid, RoomPlayerState lp) in live.PlayersBySessionId)
        {
            if (!replayed.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? rp) ||
                lp.TotalScore != rp.TotalScore ||
                lp.CurrentRoundScore != rp.CurrentRoundScore ||
                lp.CurrentSongScore != rp.CurrentSongScore ||
                lp.IsConnected != rp.IsConnected ||
                lp.UserId != rp.UserId)
            {
                throw new SimulationInvariantException(seed, step, $"Live-vs-Replay player state mismatch for '{sid}'.");
            }
        }

        for (int i = 0; i < live.RoundPlans.Count; i++)
        {
            RoomRoundPlanState lp = live.RoundPlans[i];
            RoomRoundPlanState rp = replayed.RoundPlans[i];
            if (!lp.QueuedTrackIds.SequenceEqual(rp.QueuedTrackIds) ||
                lp.IsCompleted != rp.IsCompleted ||
                lp.PlayedSongsCount != rp.PlayedSongsCount)
            {
                throw new SimulationInvariantException(seed, step, $"Live-vs-Replay queue mismatch on round {lp.GameRoundNumber}.");
            }
        }
    }
}
