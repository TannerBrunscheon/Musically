using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Shared;
using Musically.API.Persistence.Rooms;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class GrainMutationBoundaryTests
{
    [Fact]
    public void DecideCommitStartedRound_EmitsRoundStartedEvent_BackfillsHost_AndBuildsPayloads()
    {
        DateTimeOffset createdAt = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(
            Guid.NewGuid(),
            "Track One (Radio Edit)",
            "Track One",
            "Artist Alpha",
            null,
            "local",
            "/media/demo.mp3",
            0,
            30_000);

        RoomRoundPlanSpec plan = new(
            1,
            "local",
            null,
            "Local Demo Pack",
            1,
            1,
            false,
            [track.TrackId],
            [track.TrackId]);

        RoomRuntimeState state = RoomCreationRuntimePlanner.CreateRuntimeState(
            "TEST43",
            Guid.Empty,
            "Host",
            string.Empty,
            1,
            1,
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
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
            [plan],
            [track],
            createdAt);

        Guid hostId = Guid.NewGuid();
        string rawHostToken = SecurityGuards.GenerateHostToken();
        state.DisplayConnectionIds.Add("conn-stage-test");
        StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(state, hostId, rawHostToken, allowAutoAdvance: true);
        StartedRoundRecord started = new(Guid.NewGuid(), "TEST43", 1, 1, 4242, string.Empty, track, 1, 1);

        CommitStartedRoundDispatch dispatch = GameFlowDecisions.DecideCommitStartedRound(
            state,
            hostId,
            rawHostToken,
            started,
            track,
            prep,
            createdAt.AddSeconds(2));

        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(hostId, state.HostUserId);
        Assert.True(SecurityGuards.VerifyHostToken(rawHostToken, state.HostTokenHash));
        Assert.Equal(started.RoundId, dispatch.RoundConfig.RoundId);
        Assert.NotNull(dispatch.HostActiveSong);
        Assert.NotNull(dispatch.UpdatedQueue);
        Assert.IsType<RoundStartedEvent>(state.EventStream.Envelopes[^1].Payload.Value);
    }

    [Fact]
    public void RoomCreationRuntimePlanner_CreateRuntimeState_EmitsCreatedAndHostJoinedEvents()
    {
        DateTimeOffset createdAt = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        string hostHash = SecurityGuards.HashHostToken("host-secret");
        string dispHash = SecurityGuards.HashHostToken("disp-secret");

        RoomRuntimeState state = RoomCreationRuntimePlanner.CreateRuntimeState(
            "INIT43",
            hostId,
            "DJ Host",
            hostHash,
            2,
            3,
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Relative),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: true,
                SummaryDurationMs: 5000,
                ScoreboardRevealIntervalMs: 1000),
            "disp-secret",
            dispHash,
            "local",
            null,
            null,
            [],
            null,
            createdAt);

        Assert.Equal(2, state.EventStream.Envelopes.Count);
        Assert.IsType<RoomCreatedEvent>(state.EventStream.Envelopes[0].Payload.Value);
        HostJoinedEvent joined = Assert.IsType<HostJoinedEvent>(state.EventStream.Envelopes[1].Payload.Value);
        Assert.Equal(hostId, joined.HostUserId);
        Assert.Equal(hostHash, joined.HostTokenHash);
    }

    [Fact]
    public void DecideJoinPlayer_EnforcesUniqueNames_AndPermitsDisconnectedSeatReclaim()
    {
        DateTimeOffset createdAt = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = RoomCreationRuntimePlanner.CreateRuntimeState(
            "JOIN43",
            Guid.NewGuid(),
            "Host",
            SecurityGuards.HashHostToken("host"),
            1,
            1,
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs),
            "disp",
            SecurityGuards.HashHostToken("disp"),
            "local",
            null,
            null,
            [],
            null,
            createdAt);

        string playerOneSid = Guid.NewGuid().ToString("D");
        Guid playerOnePublicId = Guid.NewGuid();
        PlayerJoinDirectoryResult directoryJoin = new(
            state.RoomCode,
            playerOnePublicId,
            0,
            1);

        PlayerJoinResult joined = LifecycleDecisions.DecideJoinPlayer(
            state,
            directoryJoin,
            playerOneSid,
            userId: null,
            "Alice",
            "conn-1",
            createdAt.AddSeconds(1));

        Assert.Equal(1, joined.ActivePlayerCount);
        Assert.Equal(playerOnePublicId, joined.CallerPublicPlayerId);

        string intruderSid = Guid.NewGuid().ToString("D");
        PlayerJoinDirectoryResult intruderDirectory = new(
            state.RoomCode,
            Guid.NewGuid(),
            0,
            2);

        Assert.Throws<InvalidOperationException>(() => LifecycleDecisions.DecideJoinPlayer(
            state,
            intruderDirectory,
            intruderSid,
            userId: null,
            "alice",
            "conn-2",
            createdAt.AddSeconds(2)));

        LifecycleDecisions.DecideDisconnect(state, ConnectionRole.Player, playerOneSid, "conn-1", createdAt.AddSeconds(3));
        Assert.Equal(0, state.ActiveConnectedPlayerCount());

        PlayerJoinResult reclaimed = LifecycleDecisions.DecideJoinPlayer(
            state,
            directoryJoin,
            playerOneSid,
            userId: null,
            "Alice",
            "conn-3",
            createdAt.AddSeconds(4));

        Assert.Equal(1, reclaimed.ActivePlayerCount);
        Assert.Equal(playerOnePublicId, reclaimed.CallerPublicPlayerId);
        Assert.Contains("conn-3", state.PlayersBySessionId[playerOneSid].ConnectionIds);
    }
}
