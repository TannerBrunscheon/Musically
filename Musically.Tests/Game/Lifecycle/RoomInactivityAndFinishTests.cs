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

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomInactivityAndFinishTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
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
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Relative),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs),
            "disp-tok",
            SecurityGuards.HashHostToken("disp-tok"),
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
        state.DisplayConnectionIds.Add("conn-stage-test");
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
            new PlayerJoinDirectoryResult(playing.RoomCode, Guid.NewGuid(), 0, 1),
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
    public void EvaluateInactivityTimeout_EnforcesBufferingSkipAndPausedSummaryLobbyWindows()
    {
        // Buffering (>5m) skips the stuck song via RoundEndTransition without inflating SongsPlayed, refreshing LastActivityUtc.
        (RoomRuntimeState buffering, Guid hostId, string token, SelectedTrack track) = CreateLobbyRoom();
        StartBufferingRound(buffering, hostId, token, track, BaseUtc.AddSeconds(10));
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(4.9)).Value);

        InactivityTimeoutOutcome timedOutBuffering =
            LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(5).AddSeconds(10));
        InactivitySkipBuffering skip = Assert.IsType<InactivitySkipBuffering>(timedOutBuffering.Value);
        Assert.False(skip.SkipAction.IsGameFinished);
        Assert.Equal(RoomStatus.SongSummary, buffering.Status);
        Assert.Equal(0, buffering.SongsPlayed);
        Assert.Equal(BaseUtc.AddMinutes(5).AddSeconds(10), buffering.LastActivityUtc);
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(5).AddSeconds(25)).Value);

        // Summary stays alive for 1h connected, then finishes cleanly.
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(65)).Value);
        InactivityTimeoutOutcome summaryTimedOut =
            LifecycleDecisions.EvaluateInactivityTimeout(buffering, BaseUtc.AddMinutes(65).AddSeconds(10));
        Assert.IsType<InactivityFinishGame>(summaryTimedOut.Value);
        Assert.Equal(RoomStatus.Finished, buffering.Status);
        Assert.Equal(0, buffering.SongsPlayed);

        // Disconnected Paused freezes heartbeat_utc and honors a 1h window from LastHostConnectionLostUtc; Summary uses 1h.
        (RoomRuntimeState paused, Guid pHost, string pToken, SelectedTrack pTrack) = CreateLobbyRoom();
        paused.HostConnectionIds.Add("host-conn");
        StartBufferingRound(paused, pHost, pToken, pTrack, BaseUtc.AddSeconds(1));
        PlaybackDecisions.DecideConfirmPlaybackStarted(paused, pHost, pToken, paused.CurrentRound!.RoundId, BaseUtc.AddSeconds(2));
        PlaybackDecisions.DecidePausePlayback(paused, pHost, pToken, paused.CurrentRound.RoundId, BaseUtc.AddSeconds(5));
        Assert.True(paused.RequiresHeartbeatPersistence);

        LifecycleDecisions.DecideDisconnect(paused, ConnectionRole.Host, null, "host-conn", BaseUtc.AddMinutes(2));
        Assert.False(paused.RequiresHeartbeatPersistence);
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(paused, BaseUtc.AddMinutes(61)).Value);
        InactivityTimeoutOutcome timedOutPaused =
            LifecycleDecisions.EvaluateInactivityTimeout(paused, BaseUtc.AddMinutes(62).AddSeconds(5));
        Assert.IsType<InactivityFinishGame>(timedOutPaused.Value);
        Assert.Equal(RoomStatus.Finished, paused.Status);

        // Lobby stays active across 3h idle (both connected and disconnected from LastHostConnectionLostUtc).
        (RoomRuntimeState lobby, _, _, _) = CreateLobbyRoom();
        lobby.HostConnectionIds.Add("host-lobby");
        string pSid = Guid.NewGuid().ToString("D");
        LifecycleDecisions.DecideJoinPlayer(
            lobby,
            new PlayerJoinDirectoryResult(lobby.RoomCode, Guid.NewGuid(), 0, 1),
            pSid,
            null,
            "Bob",
            "conn-bob",
            BaseUtc.AddMinutes(30));
        Assert.Equal(BaseUtc.AddMinutes(30), lobby.LastActivityUtc);

        LifecycleDecisions.DecideDisconnect(lobby, ConnectionRole.Player, pSid, "conn-bob", BaseUtc.AddMinutes(55));
        Assert.Equal(BaseUtc.AddMinutes(30), lobby.LastActivityUtc);
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(lobby, BaseUtc.AddHours(3).AddMinutes(29)).Value);

        LifecycleDecisions.DecideDisconnect(lobby, ConnectionRole.Host, null, "host-lobby", BaseUtc.AddMinutes(60));
        RoomRuntimeSnapshot snap = RoomSnapshotMapper.Capture(lobby);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(snap, lobby.EventStream.LastSeq, []);
        Assert.Equal(BaseUtc.AddMinutes(60), restored.LastHostConnectionLostUtc);
        Assert.IsType<InactivityNoOp>(
            LifecycleDecisions.EvaluateInactivityTimeout(restored, BaseUtc.AddHours(3).AddMinutes(59)).Value);

        InactivityTimeoutOutcome timedOutLobby =
            LifecycleDecisions.EvaluateInactivityTimeout(restored, BaseUtc.AddHours(4));
        Assert.IsType<InactivityFinishGame>(timedOutLobby.Value);
        Assert.Equal(RoomStatus.Finished, restored.Status);
    }

    [Fact]
    public async Task RoomGrain_RunInactivityCheck_AndReplayExclusion_WorkEndToEnd()
    {
        if (fixture.DataSource is null) return;
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource, startTime: BaseUtc);
        using EngineTestHarness ownedHarness = harness;

        CreateRoomResultDto created = await ownedHarness.Lifecycle.CreateRoomAsync(Guid.NewGuid(), "Host", 1, "host-c1");
        IRoomGrain grain = ownedHarness.Grains.GetGrain<IRoomGrain>(created.RoomCode);

        // Before 3h, Lobby remains active.
        time.Advance(TimeSpan.FromMinutes(179));
        Assert.False(await grain.RunInactivityCheckAsync());

        // At 3h, inactivity timeout finishes the empty Lobby, emits GameEnded, and excludes zero-song room from Replay.
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.True(await grain.RunInactivityCheckAsync());

        Assert.Single(hub.GetByMethod("GameEnded"));

        await ownedHarness.DrainEventSinkAsync();
        RoomReplayLookupOutcome replayOutcome = await ownedHarness.Replay.GetReplayAsync(created.RoomCode);
        Assert.True(replayOutcome.Value is ReplayDataUnavailable);
    }
}
