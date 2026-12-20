using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Simulation;

internal static class SimulationControlActions
{
    public static readonly SelectedTrack[] CatalogTracks = Enumerable.Range(1, 18)
        .Select(i => new SelectedTrack(
            new Guid(i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1),
            $"Sim Track {i} (Deluxe)",
            $"Sim Track {i}",
            $"Sim Artist {i}",
            null,
            "local",
            $"/media/sim-{i}.mp3",
            0,
            60_000))
        .ToArray();

    public static void TryMutateQueueOrPlaylist(
        RoomRuntimeState state,
        Random rng,
        Guid hostUserId,
        string activeHostToken,
        bool allowNonDeterministicQueueOps,
        DateTimeOffset nowUtc)
    {
        if (state.RoundPlans.Count == 0)
        {
            return;
        }

        RoomRoundPlanState targetPlan = state.RoundPlans[rng.Next(state.RoundPlans.Count)];
        int gRound = targetPlan.GameRoundNumber;
        bool isCompleted = targetPlan.IsCompleted ||
            (state.CurrentGameRoundNumber > 0 && gRound < state.CurrentGameRoundNumber) ||
            (gRound == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary);
        if (isCompleted)
        {
            return;
        }

        int locked = QueueValidationHelpers.GetLockedSlotCountUnderLock(state, targetPlan);
        int op = rng.Next(5);

        if (op == 0 && targetPlan.QueuedTrackIds.Count - locked >= 2)
        {
            List<Guid> upcoming = targetPlan.QueuedTrackIds.GetRange(locked, targetPlan.QueuedTrackIds.Count - locked);
            upcoming.Reverse();
            QueuePlanMutationHelper.DecideReorder(state, hostUserId, activeHostToken, gRound, upcoming, nowUtc);
        }
        else if (op == 1 && targetPlan.QueuedTrackIds.Count > locked)
        {
            Guid? unused = CatalogTracks.Select(t => t.TrackId).FirstOrDefault(id => !targetPlan.QueuedTrackIds.Contains(id));
            if (unused is { } nextId && nextId != Guid.Empty)
            {
                int slot = rng.Next(locked + 1, targetPlan.QueuedTrackIds.Count + 1);
                QueuePlanMutationHelper.DecideReplace(state, hostUserId, activeHostToken, gRound, slot, nextId, nowUtc);
            }
        }
        else if (op == 2 && targetPlan.QueuedTrackIds.Count < 4)
        {
            Guid? unused = CatalogTracks.Select(t => t.TrackId).FirstOrDefault(id => !targetPlan.QueuedTrackIds.Contains(id));
            if (unused is { } addId && addId != Guid.Empty)
            {
                QueuePlanMutationHelper.DecideAdd(state, hostUserId, activeHostToken, gRound, addId, nowUtc);
            }
        }
        else if (op == 3 && targetPlan.QueuedTrackIds.Count > Math.Max(1, locked))
        {
            int removeSlot = targetPlan.QueuedTrackIds.Count;
            QueuePlanMutationHelper.DecideRemove(state, hostUserId, activeHostToken, gRound, removeSlot, nowUtc);
        }
        else if (op == 4 && allowNonDeterministicQueueOps && targetPlan.QueuedTrackIds.Count - locked > 0)
        {
            QueuePlanMutationHelper.DecideShuffle(state, hostUserId, activeHostToken, gRound, nowUtc);
        }
    }

    public static void UpdateRandomOptions(
        RoomRuntimeState state,
        Random rng,
        Guid hostUserId,
        string activeHostToken,
        bool allowScoringModeChange,
        DateTimeOffset nowUtc)
    {
        ScoringRulesDto? scoring = allowScoringModeChange && rng.Next(2) == 0
            ? state.Options.Scoring with
            {
                ScoringMode = state.ScoringMode == ScoringMode.Absolute ? ScoringMode.Relative : ScoringMode.Absolute
            }
            : null;
        PacingRulesDto? pacing = allowScoringModeChange
            ? state.Options.Pacing with
            {
                EndSongEarlyMode = rng.Next(2) == 0 ? EndSongEarlyMode.AllSolved : EndSongEarlyMode.Off
            }
            : null;
        UpdateRoomOptionsInputDto input = new(
            Scoring: scoring,
            Pacing: pacing,
            AutoAdvanceEnabled: rng.Next(2) == 0,
            SummaryDurationMs: rng.Next(3500, 10000),
            ScoreboardRevealIntervalMs: ScoreCalculator.AllowedRevealStepIntervalsMs[rng.Next(ScoreCalculator.AllowedRevealStepIntervalsMs.Length)]);

        RoomOptionsDecisions.DecideUpdateRoomOptions(state, hostUserId, activeHostToken, input, input.ScoreboardRevealIntervalMs, nowUtc);
    }

    public static void TryModerateActiveRoom(
        RoomRuntimeState state,
        Random rng,
        Guid hostUserId,
        string activeHostToken,
        ConcurrentDictionary<string, ConnectionBinding> connections,
        List<string> playerSids,
        DateTimeOffset nowUtc)
    {
        List<RoomPlayerState> players = state.PlayersBySessionId.Values.ToList();
        if (players.Count == 0)
        {
            return;
        }

        RoomPlayerState target = players[rng.Next(players.Count)];
        if (state.CurrentGameRoundNumber >= 1 && (rng.NextDouble() < 0.7 || players.Count <= 2))
        {
            int delta = rng.Next(-600, 800);
            if (delta == 0)
            {
                delta = 50;
            }

            int r = rng.Next(1, state.CurrentGameRoundNumber + 1);
            ModerationDecisions.DecideAdjustScore(state, hostUserId, activeHostToken, target.PublicPlayerId, r, delta, "Sim", nowUtc);
        }
        else if (players.Count > 2)
        {
            KickPlayerDispatch kicked = ModerationDecisions.DecideKickPlayer(
                state, hostUserId, activeHostToken, target.PublicPlayerId, "Sim kick", nowUtc);
            foreach (string connId in kicked.EvictedConnectionIds)
            {
                connections.TryRemove(connId, out _);
            }
            playerSids.Remove(target.PlayerSessionId);
        }
        else
        {
            string connId = target.ConnectionIds.FirstOrDefault() ?? string.Empty;
            if (!string.IsNullOrEmpty(connId) && connections.TryRemove(connId, out ConnectionBinding? binding))
            {
                LifecycleDecisions.DecideDisconnect(state, binding.Role, binding.PlayerSessionId, connId, nowUtc);
            }
        }
    }

    public static bool DisconnectHost(
        RoomRuntimeState state,
        ConcurrentDictionary<string, ConnectionBinding> connections,
        DateTimeOffset nowUtc)
    {
        string? connId = state.HostConnectionIds.FirstOrDefault();
        if (connId is not null && connections.TryRemove(connId, out ConnectionBinding? binding))
        {
            LifecycleDecisions.DecideDisconnect(state, binding.Role, binding.PlayerSessionId, connId, nowUtc);
            return false;
        }

        return state.HostConnectionIds.Count > 0;
    }

    public static void RebindActiveConnectionsAfterReplay(
        RoomRuntimeState replayed,
        ConcurrentDictionary<string, ConnectionBinding> connections,
        bool hostConnected,
        bool displayConnected)
    {
        if (hostConnected)
        {
            replayed.HostConnectionIds.Add("conn-host-replay");
            connections["conn-host-replay"] = new ConnectionBinding(replayed.RoomCode, ConnectionRole.Host, null);
        }

        if (displayConnected)
        {
            replayed.DisplayConnectionIds.Add("conn-stage-replay");
            connections["conn-stage-replay"] = new ConnectionBinding(replayed.RoomCode, ConnectionRole.Display, null);
        }

        foreach (RoomPlayerState p in replayed.PlayersBySessionId.Values)
        {
            if (p.IsConnected)
            {
                string conn = $"conn-p-replay-{p.PlayerSessionId}";
                p.ConnectionIds.Add(conn);
                connections[conn] = new ConnectionBinding(replayed.RoomCode, ConnectionRole.Player, p.PlayerSessionId);
            }
        }
    }
}
