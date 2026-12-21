using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Guessing;
using Musically.API.Game.Options;
using Musically.API.Game.Shared;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class ConfigurablePacingTests
{
    [Fact]
    public void PlayerPass_WhenAllowed_KeepsPartialPoints_LocksFurtherGuesses_AndReplays()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Scoring = GameRulesPresets.Classic.Options.Scoring with { DecayCurve = DecayCurve.Flat },
            Pacing = GameRulesPresets.Classic.Options.Pacing with { AllowPlayerPass = true }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, ["sid-1"], out Guid roundId);

        // Partial solve: Title only (500 pts)
        GuessDecisionResult titleResult = GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "Night Drive", t0.AddSeconds(5));
        if (titleResult.Outcome is not GuessAcceptedOutcome accepted)
        {
            Assert.Fail($"Expected GuessAcceptedOutcome, got {titleResult.Outcome}");
            return;
        }
        Assert.Equal(500, accepted.PointsAwarded);
        Assert.False(accepted.FullySolved);

        // Player passes -> keeps 500 pts and is done
        Assert.True(GuessEvaluationDecisions.DecidePassCurrentSong(state, "sid-1", roundId, t0.AddSeconds(6)));
        Assert.True(state.HasPlayerPassed("sid-1"));
        Assert.True(state.IsPlayerDoneWithCurrentSong("sid-1"));
        Assert.True(state.ShouldEndSongEarly());
        Assert.Equal(500, state.PlayersBySessionId["sid-1"].TotalScore);

        // Further guesses rejected with PlayerPassed
        GuessDecisionResult afterPass = GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "Synth Band", t0.AddSeconds(7));
        if (afterPass.Outcome is not GuessRejectedOutcome rej)
        {
            Assert.Fail($"Expected GuessRejectedOutcome, got {afterPass.Outcome}");
            return;
        }
        Assert.Equal("PlayerPassed", rej.Reason);

        // Replay preserves passed state and score
        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        Assert.True(replayed.HasPlayerPassed("sid-1"));
        Assert.Equal(500, replayed.PlayersBySessionId["sid-1"].TotalScore);
    }

    [Fact]
    public void PlayerPass_WhenDisabled_ReturnsFalse()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Pacing = GameRulesPresets.Classic.Options.Pacing with { AllowPlayerPass = false }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, ["sid-1"], out Guid roundId);
        Assert.False(GuessEvaluationDecisions.DecidePassCurrentSong(state, "sid-1", roundId, t0.AddSeconds(5)));
        Assert.False(state.HasPlayerPassed("sid-1"));
    }

    [Fact]
    public void EndSongEarlyMode_PercentSolved_And_FirstNSolvers_TriggerAtThresholds()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);

        RoomOptionsDto percentOpts = GameRulesPresets.Classic.Options with
        {
            Pacing = GameRulesPresets.Classic.Options.Pacing with
            {
                AllowPlayerPass = true,
                EndSongEarlyMode = EndSongEarlyMode.PercentSolved,
                EndSongEarlyThreshold = 50
            }
        };
        RoomRuntimeState percentState = CreateActiveRoom(percentOpts, track, t0, ["s1", "s2", "s3", "s4"], out Guid r1);
        GuessEvaluationDecisions.DecidePassCurrentSong(percentState, "s1", r1, t0.AddSeconds(3));
        Assert.False(percentState.ShouldEndSongEarly());
        GuessEvaluationDecisions.DecidePassCurrentSong(percentState, "s2", r1, t0.AddSeconds(4));
        Assert.True(percentState.ShouldEndSongEarly());

        RoomOptionsDto firstNOpts = GameRulesPresets.Classic.Options with
        {
            Pacing = GameRulesPresets.Classic.Options.Pacing with
            {
                AllowPlayerPass = true,
                EndSongEarlyMode = EndSongEarlyMode.FirstNSolvers,
                EndSongEarlyThreshold = 2
            }
        };
        RoomRuntimeState firstNState = CreateActiveRoom(firstNOpts, track, t0, ["s1", "s2", "s3"], out Guid r2);
        GuessEvaluationDecisions.DecidePassCurrentSong(firstNState, "s1", r2, t0.AddSeconds(3));
        Assert.False(firstNState.ShouldEndSongEarly());
        GuessEvaluationDecisions.DecidePassCurrentSong(firstNState, "s2", r2, t0.AddSeconds(4));
        Assert.True(firstNState.ShouldEndSongEarly());
    }

    [Fact]
    public void LockRoomAfterStart_BlocksNewPlayers_AllowsReconnect()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Pacing = GameRulesPresets.Classic.Options.Pacing with { LockRoomAfterStart = true }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, ["existing"], out _);

        // New player rejected once started
        Assert.Throws<InvalidOperationException>(() =>
            LifecycleDecisions.DecideJoinPlayer(
                state,
                new PlayerJoinDirectoryResult("PAC1", Guid.NewGuid(), 0, 2),
                "latecomer",
                null,
                "LatePlayer",
                "conn-late",
                t0.AddSeconds(5)));

        // Existing player allowed to reconnect
        PlayerJoinResult reconnect = LifecycleDecisions.DecideJoinPlayer(
            state,
            new PlayerJoinDirectoryResult("PAC1", state.PlayersBySessionId["existing"].PublicPlayerId, 0, 1),
            "existing",
            null,
            "Player_existing",
            "conn-reconnect",
            t0.AddSeconds(6));
        Assert.NotNull(reconnect.Snapshot);
    }

    [Fact]
    public void ReplayBuilder_TitleOnly_SkipsHiddenArtistReveals()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Matching = GameRulesPresets.Classic.Options.Matching with { RequiredTargets = RequiredTargets.TitleOnly }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, ["s1"], out Guid roundId);
        state.RecordAndApplyEvent(new RoundCompletedEvent(roundId, 1, 1, RoomStatus.Finished), t0.AddSeconds(55));

        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(state.EventStream.Envelopes);
        Assert.NotNull(replay);
        Assert.DoesNotContain(
            replay.Events,
            e => e.Kind == GameTapeEventKind.CharRevealed && e.Reveal?.Target == RevealTarget.Artist);
    }

    private static RoomRuntimeState CreateActiveRoom(
        RoomOptionsDto options,
        SelectedTrack track,
        DateTimeOffset t0,
        string[] sessionIds,
        out Guid roundId)
    {
        RoomRuntimeState state = new("PAC1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("ht"), 1, 1, options: options, createdAtUtc: t0);
        state.RecordAndApplyEvent(new RoomCreatedEvent(state.HostUserId, "Host", state.HostTokenHash, 1, 1, options, null, null, "local", null, [track.TrackId], [], [track]), t0);
        foreach (string sid in sessionIds)
        {
            state.RecordAndApplyEvent(new PlayerJoinedEvent(sid, Guid.NewGuid(), null, $"Player_{sid}", 0), t0);
            state.PlayersBySessionId[sid].ConnectionIds.Add($"conn-{sid}");
        }
        roundId = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(roundId, 1, 1, 1, track, 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(roundId), t0.AddSeconds(2));
        return state;
    }
}
