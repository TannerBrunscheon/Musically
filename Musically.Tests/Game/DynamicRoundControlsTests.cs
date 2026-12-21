using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class DynamicRoundControlsTests
{
    [Fact]
    public void AddGameRound_AppendsPlan_UpdatesTotalRounds_AndReplays()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack[] tracks = MakeTracks(4);
        RoomRuntimeState state = CreateRoomWithPlans(2, 2, tracks, t0, out Guid hostId, out string hostToken);

        RoundPlanMutationDispatch dispatch = QueueRoundPlanDecisions.DecideAddGameRound(
            state,
            hostId,
            hostToken,
            "local",
            null,
            "Bonus Pack",
            requestedSongCount: 2,
            tracks,
            tracks.Select(t => t.TrackId).ToArray(),
            t0.AddSeconds(10));

        Assert.Equal(3, state.TotalRounds);
        Assert.Equal(3, state.RoundPlans.Count);
        Assert.Equal(3, dispatch.Queue.Rounds.Count);
        Assert.Equal("Bonus Pack", state.GetRoundPlan(3)!.PlaylistName);
        Assert.False(dispatch.TransitionedToFinished);

        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        Assert.Equal(3, replayed.TotalRounds);
        Assert.Equal(3, replayed.RoundPlans.Count);
        Assert.Equal("Bonus Pack", replayed.GetRoundPlan(3)!.PlaylistName);
    }

    [Fact]
    public void RemoveGameRound_MiddleUnstarted_RenumbersSequentially_AndReplays()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack[] tracks = MakeTracks(6);
        RoomRuntimeState state = CreateRoomWithPlans(3, 2, tracks, t0, out Guid hostId, out string hostToken);
        state.RoundPlans[1].PlaylistName = "Round Two";
        state.RoundPlans[2].PlaylistName = "Round Three";

        // Start Round 1 so Round 1 is locked, Rounds 2 & 3 are unstarted
        Guid r1 = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(r1, 1, 1, 1, tracks[0], 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(r1), t0.AddSeconds(2));

        // Remove Round 2 -> Round 3 becomes Round 2
        RoundPlanMutationDispatch dispatch = QueueRoundPlanDecisions.DecideRemoveGameRound(
            state, hostId, hostToken, 2, t0.AddSeconds(5));

        Assert.Equal(2, state.TotalRounds);
        Assert.Equal([1, 2], state.RoundPlans.Select(p => p.GameRoundNumber).ToArray());
        Assert.Equal("Round Three", state.GetRoundPlan(2)!.PlaylistName);
        Assert.NotNull(dispatch.UpdatedContext);
        Assert.Equal(2, dispatch.UpdatedContext!.TotalGameRounds);

        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        Assert.Equal(2, replayed.TotalRounds);
        Assert.Equal([1, 2], replayed.RoundPlans.Select(p => p.GameRoundNumber).ToArray());
    }

    [Fact]
    public void RemoveGameRound_BlocksStartedCompleted_AndLastRemainingRound()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack[] tracks = MakeTracks(4);
        RoomRuntimeState state = CreateRoomWithPlans(2, 2, tracks, t0, out Guid hostId, out string hostToken);

        Guid r1 = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(r1, 1, 1, 1, tracks[0], 42), t0.AddSeconds(1));

        Assert.Throws<InvalidOperationException>(() =>
            QueueRoundPlanDecisions.DecideRemoveGameRound(state, hostId, hostToken, 1, t0.AddSeconds(2)));

        RoomRuntimeState singleRound = CreateRoomWithPlans(1, 2, tracks, t0, out Guid h2, out string t2);
        Assert.Throws<InvalidOperationException>(() =>
            QueueRoundPlanDecisions.DecideRemoveGameRound(singleRound, h2, t2, 1, t0.AddSeconds(2)));
    }

    [Fact]
    public void RemoveGameRound_LastFutureRoundOnRoundSummary_TransitionsToFinished()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack[] tracks = MakeTracks(4);
        RoomRuntimeState state = CreateRoomWithPlans(2, 1, tracks, t0, out Guid hostId, out string hostToken);

        Guid r1 = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(r1, 1, 1, 1, tracks[0], 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(r1), t0.AddSeconds(2));
        state.RecordAndApplyEvent(new RoundCompletedEvent(r1, 1, 1, RoomStatus.RoundSummary), t0.AddSeconds(30));

        RoundPlanMutationDispatch dispatch = QueueRoundPlanDecisions.DecideRemoveGameRound(
            state, hostId, hostToken, 2, t0.AddSeconds(35));

        Assert.True(dispatch.TransitionedToFinished);
        Assert.Equal(RoomStatus.Finished, state.Status);
        Assert.Equal(1, state.TotalRounds);
        Assert.NotNull(dispatch.FinishedSummary);

        // Once finished, adding or removing rounds is blocked
        Assert.Throws<InvalidOperationException>(() =>
            QueueRoundPlanDecisions.DecideAddGameRound(
                state, hostId, hostToken, "local", null, "Late", 1, tracks, tracks.Select(t => t.TrackId).ToArray(), t0.AddSeconds(40)));
    }

    [Fact]
    public void SnapshotRoundTrip_PreservesGuessAttempts_PassedSessionIds_AndDynamicRounds()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack[] tracks = MakeTracks(4);
        RoomRuntimeState state = CreateRoomWithPlans(2, 2, tracks, t0, out Guid hostId, out string hostToken);
        state.RecordAndApplyEvent(new PlayerJoinedEvent("p1", Guid.NewGuid(), null, "Alice", 0), t0);
        Guid r1 = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(r1, 1, 1, 1, tracks[0], 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(r1), t0.AddSeconds(2));
        state.RecordAndApplyEvent(new GuessRejectedEvent(r1, "p1", "WrongGuess", 1000, 0), t0.AddSeconds(3));
        state.RecordAndApplyEvent(new PlayerPassedEvent(r1, "p1", state.PlayersBySessionId["p1"].PublicPlayerId, "Alice"), t0.AddSeconds(4));
        QueueRoundPlanDecisions.DecideAddGameRound(state, hostId, hostToken, "local", null, "Bonus", 1, tracks, tracks.Select(t => t.TrackId).ToArray(), t0.AddSeconds(5));

        string json = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(state));
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(RoomSnapshotMapper.Deserialize(json), 0, []);

        Assert.Equal(3, restored.TotalRounds);
        Assert.Equal(3, restored.RoundPlans.Count);
        Assert.Equal(1, restored.GuessAttemptsBySessionId.GetValueOrDefault("p1"));
        Assert.True(restored.HasPlayerPassed("p1"));
    }

    private static SelectedTrack[] MakeTracks(int count) =>
        Enumerable.Range(1, count)
            .Select(i => new SelectedTrack(Guid.NewGuid(), $"Song {i}", $"Song {i}", $"Artist {i}", null, "local", $"/media/{i}", 0, 60000))
            .ToArray();

    private static RoomRuntimeState CreateRoomWithPlans(
        int totalRounds,
        int songsPerRound,
        SelectedTrack[] tracks,
        DateTimeOffset t0,
        out Guid hostId,
        out string hostToken)
    {
        hostId = Guid.NewGuid();
        hostToken = "ht-test";
        string hash = SecurityGuards.HashHostToken(hostToken);
        RoomOptionsDto options = GameRulesPresets.Classic.Options;
        List<RoomRoundPlanSpec> plans = Enumerable.Range(1, totalRounds)
            .Select(r => new RoomRoundPlanSpec(
                r,
                "local",
                null,
                $"Pack {r}",
                songsPerRound,
                songsPerRound,
                false,
                tracks.Select(t => t.TrackId).ToArray(),
                tracks.Take(songsPerRound).Select(t => t.TrackId).ToArray()))
            .ToList();

        RoomRuntimeState state = new("DYN1", hostId, "Host", hash, totalRounds, songsPerRound, options: options, createdAtUtc: t0);
        state.RecordAndApplyEvent(
            new RoomCreatedEvent(hostId, "Host", hash, totalRounds, songsPerRound, options, null, null, "local", null, tracks.Select(t => t.TrackId).ToArray(), plans, tracks),
            t0);
        return state;
    }
}
