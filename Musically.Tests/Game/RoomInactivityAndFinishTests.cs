using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Guessing;
using Musically.API.Game.Playback;
using Musically.API.Game.Replay;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Persistence.Rooms;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

public sealed class RoomInactivityAndFinishTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);

    private static (RoomRuntimeState State, Guid HostId, string HostToken, SelectedTrack Track) CreateLobbyRoom()
    {
        Guid hostId = Guid.NewGuid();
        string rawHostToken = SecurityGuards.GenerateHostToken();
        SelectedTrack track = new(
            Guid.NewGuid(),
            "Hidden Track (Radio Edit)",
            "Hidden Track",
            "Hidden Artist",
            null,
            "local",
            "/media/demo.mp3",
            0,
            60_000);

        RoomRuntimeState state = RoomCreationRuntimePlanner.CreateRuntimeState(
            "FIN43",
            hostId,
            "Host",
            SecurityGuards.HashHostToken(rawHostToken),
            2,
            2,
            ScoringMode.Relative,
            "disp-tok",
            SecurityGuards.HashHostToken("disp-tok"),
            autoAdvance: false,
            RoomRuntimeState.DefaultSummaryDurationMs,
            endSongEarlyEnabled: true,
            ScoreCalculator.DefaultRevealStepIntervalMs,
            "local",
            null,
            [track.TrackId],
            [
                new RoomRoundPlanSpec(1, "local", null, "Demo", 2, 2, false, [track.TrackId], [track.TrackId]),
                new RoomRoundPlanSpec(2, "local", null, "Demo", 2, 2, false, [track.TrackId], [track.TrackId])
            ],
            [track],
            BaseUtc);

        return (state, hostId, rawHostToken, track);
    }

    private static void StartBufferingRound(RoomRuntimeState state, Guid hostId, string rawHostToken, SelectedTrack track, DateTimeOffset atUtc)
    {
        StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(state, hostId, rawHostToken, allowAutoAdvance: false);
        StartedRoundRecord started = new(Guid.NewGuid(), state.RoomCode, 1, 1, 777, string.Empty, track, 1, 1);
        GameFlowDecisions.DecideCommitStartedRound(state, hostId, rawHostToken, started, track, prep, atUtc);
    }

    [Fact]
    public void DecideFinishGame_FinishesCleanlyFromLobbyBufferingPlayingAndPaused_WithZeroSongSpoilerGate()
    {
        (RoomRuntimeState lobby, Guid hostId, string token, _) = CreateLobbyRoom();
        FinishGameDispatch lobbyFinish = LifecycleDecisions.DecideFinishGame(lobby, hostId, token, allowAutoAdvance: false, BaseUtc.AddSeconds(5));
        Assert.Equal(RoomStatus.Finished, lobby.Status);
        Assert.Equal(0, lobby.SongsPlayed);
        Assert.Equal("Game Complete", lobbyFinish.SummaryDetails.SongTitle);
        Assert.Empty(lobbyFinish.FinalLeaderboard);
        Assert.Null(GameTapeReplayBuilder.Build(lobby.EventStream.Envelopes));

        (RoomRuntimeState buffering, Guid bHost, string bToken, SelectedTrack track) = CreateLobbyRoom();
        StartBufferingRound(buffering, bHost, bToken, track, BaseUtc.AddSeconds(1));
        FinishGameDispatch bufferFinish = LifecycleDecisions.DecideFinishGame(buffering, bHost, bToken, allowAutoAdvance: false, BaseUtc.AddSeconds(10));
        Assert.Equal(RoomStatus.Finished, buffering.Status);
        Assert.Equal(0, buffering.SongsPlayed);
        Assert.Equal("Game Complete", bufferFinish.SummaryDetails.SongTitle);
        Assert.Null(GameTapeReplayBuilder.Build(buffering.EventStream.Envelopes));

        (RoomRuntimeState playing, Guid pHost, string pToken, SelectedTrack pTrack) = CreateLobbyRoom();
        StartBufferingRound(playing, pHost, pToken, pTrack, BaseUtc.AddSeconds(1));
        string sid = Guid.NewGuid().ToString("D");
        LifecycleDecisions.DecideJoinPlayer(
            playing,
            new PlayerJoinResult(playing.BuildSyncSnapshot(sid, false, BaseUtc), 1, [], Guid.NewGuid()),
            sid,
            null,
            "Alice",
            "conn-1",
            BaseUtc.AddSeconds(2));
        PlaybackDecisions.DecideConfirmPlaybackStarted(playing, pHost, pToken, playing.CurrentRound!.RoundId, BaseUtc.AddSeconds(3));
        GuessEvaluationDecisions.EvaluateGuess(playing, sid, playing.CurrentRound.RoundId, "Hidden TitleGuessNope", BaseUtc.AddSeconds(4));
        GuessEvaluationDecisions.EvaluateGuess(playing, sid, playing.CurrentRound.RoundId, "Hidden Track", BaseUtc.AddSeconds(5));

        FinishGameDispatch playFinish = LifecycleDecisions.DecideFinishGame(playing, pHost, pToken, allowAutoAdvance: false, BaseUtc.AddSeconds(8));
        Assert.Equal(RoomStatus.Finished, playing.Status);
        Assert.Equal(1, playing.SongsPlayed);
        Assert.Equal("Hidden Track", playFinish.SummaryDetails.SongTitle);
        Assert.NotEmpty(playFinish.FinalLeaderboard);
        Assert.True(playFinish.FinalLeaderboard[0].TotalScore > 0);
        Assert.NotNull(GameTapeReplayBuilder.Build(playing.EventStream.Envelopes));

        // Skipping directly from Buffering -> RoundSummary counts as entering summary (Replay remains available).
        (RoomRuntimeState skipped, Guid sHost, string sToken, SelectedTrack sTrack) = CreateLobbyRoom();
        StartBufferingRound(skipped, sHost, sToken, sTrack, BaseUtc.AddSeconds(1));
        PlaybackDecisions.DecideSkipCurrentSong(skipped, sHost, sToken, skipped.CurrentRound!.RoundId, BaseUtc.AddSeconds(2));
        LifecycleDecisions.DecideFinishGame(skipped, sHost, sToken, allowAutoAdvance: false, BaseUtc.AddSeconds(3));
        Assert.True(skipped.SongsPlayed >= 1);
        Assert.NotNull(GameTapeReplayBuilder.Build(skipped.EventStream.Envelopes));
    }

    [Fact]
    public void EvaluateInactivityTimeout_EnforcesBufferingPausedAndIdleWindows_AndFreezesDisconnectedPausedHeartbeat()
    {
        (RoomRuntimeState buffering, Guid hostId, string token, SelectedTrack track) = CreateLobbyRoom();
        StartBufferingRound(buffering, hostId, token, track, BaseUtc.AddSeconds(10));
        Assert.Null(LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(4.9)));
        FinishGameDispatch? timedOutBuffering = LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(5).AddSeconds(10));
        Assert.NotNull(timedOutBuffering);
        Assert.Equal(RoomStatus.Finished, buffering.Status);

        (RoomRuntimeState paused, Guid pHost, string pToken, SelectedTrack pTrack) = CreateLobbyRoom();
        paused.HostConnectionIds.Add("host-conn");
        StartBufferingRound(paused, pHost, pToken, pTrack, BaseUtc.AddSeconds(1));
        PlaybackDecisions.DecideConfirmPlaybackStarted(paused, pHost, pToken, paused.CurrentRound!.RoundId, BaseUtc.AddSeconds(2));
        PlaybackDecisions.DecidePausePlayback(paused, pHost, pToken, paused.CurrentRound.RoundId, BaseUtc.AddSeconds(5));
        Assert.True(paused.RequiresHeartbeatPersistence);

        LifecycleDecisions.DecideDisconnect(paused, ConnectionRole.Host, null, "host-conn", BaseUtc.AddMinutes(2));
        Assert.False(paused.RequiresHeartbeatPersistence);
        Assert.Null(LifecycleDecisions.EvaluateInactivityTimeout(paused, BaseUtc.AddMinutes(15)));
        FinishGameDispatch? timedOutPaused = LifecycleDecisions.EvaluateInactivityTimeout(paused, BaseUtc.AddMinutes(15).AddSeconds(6));
        Assert.NotNull(timedOutPaused);
        Assert.Equal(RoomStatus.Finished, paused.Status);

        (RoomRuntimeState lobby, _, _, _) = CreateLobbyRoom();
        string pSid = Guid.NewGuid().ToString("D");
        LifecycleDecisions.DecideJoinPlayer(
            lobby,
            new PlayerJoinResult(lobby.BuildSyncSnapshot(pSid, false, BaseUtc), 1, [], Guid.NewGuid()),
            pSid,
            null,
            "Bob",
            "conn-bob",
            BaseUtc.AddMinutes(30));
        Assert.Equal(BaseUtc.AddMinutes(30), lobby.LastActivityUtc);

        LifecycleDecisions.DecideDisconnect(lobby, ConnectionRole.Player, pSid, "conn-bob", BaseUtc.AddMinutes(55));
        Assert.Equal(BaseUtc.AddMinutes(30), lobby.LastActivityUtc);
        Assert.Null(LifecycleDecisions.EvaluateInactivityTimeout(lobby, BaseUtc.AddMinutes(89)));

        RoomRuntimeSnapshot snap = RoomSnapshotMapper.Capture(lobby);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(snap, lobby.EventStream.LastSeq, []);
        Assert.Equal(BaseUtc.AddMinutes(30), restored.LastActivityUtc);

        FinishGameDispatch? timedOutLobby = LifecycleDecisions.EvaluateInactivityTimeout(restored, BaseUtc.AddMinutes(90));
        Assert.NotNull(timedOutLobby);
        Assert.Equal(RoomStatus.Finished, restored.Status);
    }

    [Fact]
    public async Task RoomGrain_RunInactivityCheck_AndReplayExclusion_WorkEndToEnd()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(startTime: BaseUtc);
        using EngineTestHarness ownedHarness = harness;

        CreateRoomResultDto created = await ownedHarness.Lifecycle.CreateRoomAsync(Guid.NewGuid(), "Host", 1, "host-c1");
        IRoomGrain grain = ownedHarness.Grains.GetGrain<IRoomGrain>(created.RoomCode);

        // Before 60m, Lobby remains active.
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.False(await grain.RunInactivityCheckAsync());

        // At 60m, inactivity timeout finishes the empty Lobby, emits GameEnded, and excludes zero-song room from Replay.
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.True(await grain.RunInactivityCheckAsync());

        Assert.Single(hub.GetByMethod("GameEnded"));

        await ownedHarness.DrainEventSinkAsync();
        RoomReplayLookupOutcome replayOutcome = await ownedHarness.Replay.GetReplayAsync(created.RoomCode);
        Assert.True(replayOutcome.Value is ReplayDataUnavailable);
    }
}
