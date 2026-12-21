using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class RoomStateMachineTests
{
    public static IEnumerable<object[]> AllTransitionPairs()
    {
        foreach (RoomStatus from in Enum.GetValues<RoomStatus>())
        {
            foreach (RoomStatus to in Enum.GetValues<RoomStatus>())
            {
                bool expectedAllowed = RoomStateMachine.AllowedTransitions.TryGetValue(from, out IReadOnlyList<RoomStatus>? targets) &&
                    targets.Contains(to);
                yield return [from, to, expectedAllowed];
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllTransitionPairs))]
    public void AllowedTransitions_EnforcesFullSevenBySevenMatrix(RoomStatus from, RoomStatus to, bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, RoomStateMachine.CanTransition(from, to));

        if (expectedAllowed)
        {
            RoomStateMachine.ValidateTransition(from, to, "advance");
        }
        else
        {
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
                RoomStateMachine.ValidateTransition(from, to, "advance"));
            Assert.Contains(from.ToString(), ex.Message);
        }
    }

    [Fact]
    public void RoomRuntimeState_AtomicTransitions_UpdateCoupledFieldsAndRejectIllegalJumps()
    {
        DateTimeOffset now = new(2026, 12, 13, 14, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("FSM1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("tok"), 2);

        Assert.True(state.IsLobby);
        Assert.True(state.CanStartNextRound);
        Assert.False(state.RequiresHeartbeatPersistence);

        // Cannot pause or start playback directly from Lobby; closing from Lobby transitions to Finished.
        Assert.Throws<InvalidOperationException>(() => state.StartPlaying(now));
        Assert.Throws<InvalidOperationException>(() => state.PausePlayback(0, now));

        RoomRuntimeState lobbyRoom = new("LOB1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("tok"), 1);
        lobbyRoom.FinishGame();
        Assert.True(lobbyRoom.IsFinished);
        Assert.Throws<InvalidOperationException>(() => lobbyRoom.FinishGame());

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(1));
        RoomRoundConfig round = new(
            Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/media/1", "Title",
            "Title", "Artist", null, 0, 30000, 1,
            schedule.InitialTitleMask, schedule.InitialArtistMask, schedule);

        state.BeginBufferingRound(round);
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.True(state.IsActiveSongPhase);
        Assert.True(state.RequiresHeartbeatPersistence);

        state.StartPlaying(now);
        Assert.True(state.IsPlaying);
        Assert.Equal(now, state.StartedAtUtc);

        state.PausePlayback(4000, now.AddSeconds(4));
        Assert.True(state.IsPaused);
        Assert.Equal(4000, state.LastKnownAudioOffsetMs);

        state.ResumePlayback(pausedDeltaMs: 3000, now.AddSeconds(7));
        Assert.True(state.IsPlaying);
        Assert.Equal(3000, state.PausedDurationMs);
        Assert.Null(state.PausedAtUtc);

        state.CompleteActiveSong(RoomStatus.RoundSummary, now.AddSeconds(10));
        Assert.True(state.IsSummaryPhase);
        Assert.True(state.RoundEndDispatched);

        state.FinishGame();
        Assert.True(state.IsFinished);
        Assert.False(state.RequiresHeartbeatPersistence);
        Assert.Throws<InvalidOperationException>(() => state.BeginBufferingRound(round));
    }
}
