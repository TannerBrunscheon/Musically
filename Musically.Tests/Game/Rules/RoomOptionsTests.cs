using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Game.Options;
using Musically.API.Gateways;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Game;

[Collection(RoomEngineCollection.Name)]
public sealed class RoomOptionsTests(RoomEngineDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetTablesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UpdateRoomOptions_EnforcesLobbyScoringModeLock_LiveEndSongEarly_RevealPresets_AndPostgresRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid t1 = Guid.NewGuid();
        Guid t2 = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES
                (@t1, 'local', 'Option Alpha', 'Option Alpha', 'Artist Alpha', '/media/opt1', 0, 30000, true),
                (@t2, 'local', 'Option Beta', 'Option Beta', 'Artist Beta', '/media/opt2', 0, 30000, true);
            """, new { t1, t2 });

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 13, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle pgStores = new(fixture.DataSource);
        FakeHubContext hub1 = new();
        using EngineTestHarness node1 = pgStores.CreateHarness(hub1, time, "opt-node-1");

        Guid hostId = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@hostId, @sub, @email, 'HostOptions');
            """, new { hostId, sub = $"opt-sub-{hostId:N}", email = $"opt-{hostId:N}@musically.test" });

        CreateRoomResultDto room = await node1.Lifecycle.CreateRoomAsync(
            hostId,
            "HostOptions",
            totalRounds: 1,
            connectionId: "conn-host-opt",
            autoAdvance: false,
            summaryDurationMs: 5000,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            endSongEarlyEnabled: false,
            scoreboardRevealIntervalMs: 2000);

        // Snapshot exposes persisted room options in Lobby
        RoomSyncSnapshotDto lobbySnap = await node1.Membership.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-opt2");
        Assert.NotNull(lobbySnap.RoomOptions);
        Assert.Equal(ScoringMode.Absolute, lobbySnap.RoomOptions!.Scoring.ScoringMode);
        Assert.Equal(EndSongEarlyMode.Off, lobbySnap.RoomOptions.Pacing.EndSongEarlyMode);
        Assert.Equal(2000, lobbySnap.RoomOptions.ScoreboardRevealIntervalMs);

        // Invalid reveal speed preset rejected with ArgumentException
        await Assert.ThrowsAsync<ArgumentException>(() =>
            node1.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(ScoreboardRevealIntervalMs: 750)));

        // Valid Lobby update: flip ScoringMode to Relative, turn AutoAdvance ON, set reveal speed Instant (0ms)
        RoomOptionsDto lobbyUpdated = await node1.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
            hostId,
            room.HostToken,
            new UpdateRoomOptionsInputDto(
                Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Relative),
                AutoAdvanceEnabled: true,
                SummaryDurationMs: 6000,
                ScoreboardRevealIntervalMs: 0));
        Assert.Equal(ScoringMode.Relative, lobbyUpdated.Scoring.ScoringMode);
        Assert.True(lobbyUpdated.AutoAdvanceEnabled);
        Assert.Equal(6000, lobbyUpdated.SummaryDurationMs);
        Assert.Equal(0, lobbyUpdated.ScoreboardRevealIntervalMs);
        Assert.Single(hub1.GetByMethod("RoomOptionsUpdated"));

        // Recompute hold for Instant preset (0ms) is 0
        Assert.Equal(0, ScoreCalculator.ComputeScoreboardRevealHoldMs(15, 0));

        string aliceSid = Guid.NewGuid().ToString("D");
        await node1.Membership.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "AliceOpt", "conn-alice-opt");

        // Start Song 1 (with EndSongEarlyEnabled == false)
        await node1.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
        await node1.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.True(node1.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

        // Changing any Game Rules sub-record after game started MUST throw InvalidOperationException
        InvalidOperationException lockEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            node1.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Absolute))));
        Assert.Contains("Game rules", lockEx.Message);
        Assert.Equal(ScoringMode.Relative, state!.ScoringMode);

        string song1Title = state!.CurrentRound!.CleanTitle;
        string song1Artist = state.CurrentRound.ArtistName;

        // Alice solves both Title & Artist while EndSongEarlyMode == Off -> next tick keeps Playing!
        await node1.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, r1, song1Title, caller: null, connectionId: "conn-alice-opt");
        await node1.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, r1, song1Artist, caller: null, connectionId: "conn-alice-opt");
        await node1.ProcessTickAsync();
        Assert.Equal(RoomStatus.Playing, state.Status);

        // Changing Pacing mid-game is also Lobby-locked; live reveal interval stays editable.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            node1.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(Pacing: new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved))));
        RoomOptionsDto liveUpdated = await node1.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
            hostId,
            room.HostToken,
            new UpdateRoomOptionsInputDto(ScoreboardRevealIntervalMs: 1000));
        Assert.Equal(1000, liveUpdated.ScoreboardRevealIntervalMs);
        await node1.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.Equal(RoomStatus.SongSummary, state.Status);
        await node1.DrainEventSinkAsync();

        // Crash & recover from Postgres -> verify all room options survived cleanly!
        await conn.ExecuteAsync("UPDATE rooms SET heartbeat_utc = now() - interval '10 seconds' WHERE room_code = @RoomCode;", new { room.RoomCode });
        FakeHubContext hub2 = new();
        using EngineTestHarness node2 = pgStores.CreateHarness(hub2, time, "opt-node-2");
        await node2.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.True(node2.TryGetRoomState(room.RoomCode, out RoomRuntimeState? recovered));
        Assert.Equal(ScoringMode.Relative, recovered!.ScoringMode);
        Assert.Equal(EndSongEarlyMode.Off, recovered.Options.Pacing.EndSongEarlyMode);
        Assert.True(recovered.AutoAdvanceEnabled);
        Assert.Equal(6000, recovered.SummaryDurationMs);
        Assert.Equal(1000, recovered.ScoreboardRevealIntervalMs);
    }

    [Fact]
    public void RoomOptionsDecisions_DecideUpdateRoomOptions_RebasesSummaryTimerOnAutoAdvanceEnable_AndLocksScoringOutsideLobby()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        DateTimeOffset now = new(2026, 12, 13, 12, 30, 0, TimeSpan.Zero);
        RoomRuntimeState state = new(
            "OPT1",
            hostId,
            "Host",
            SecurityGuards.HashHostToken(hostToken),
            2,
            options: new RoomOptionsDto(
                Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                Reveals: new RevealRulesDto(),
                Matching: new MatchingRulesDto(),
                Pacing: new PacingRulesDto(),
                AutoAdvanceEnabled: false))
        {
            ScoreboardRevealCompleted = true
        };
        state.HydrateRecoveredStatus(RoomStatus.RoundSummary);

        Assert.Throws<InvalidOperationException>(() => RoomOptionsDecisions.DecideUpdateRoomOptions(
            state, hostId, hostToken, new UpdateRoomOptionsInputDto(Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Relative)), null, now));

        UpdatedRoomOptionsDispatch dispatch = RoomOptionsDecisions.DecideUpdateRoomOptions(
            state,
            hostId,
            hostToken,
            new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 999999, ScoreboardRevealIntervalMs: 1000),
            validatedRevealMs: 1000,
            now);

        Assert.True(dispatch.UpdatedOptions.AutoAdvanceEnabled);
        Assert.Equal(RoomRuntimeState.MaxSummaryDurationMs, dispatch.UpdatedOptions.SummaryDurationMs);
        Assert.Equal(1000, dispatch.UpdatedOptions.ScoreboardRevealIntervalMs);
        Assert.Equal(now, state.RoundSummaryEnteredAtUtc);
        Assert.Equal(now, state.ScoreboardRevealCompletedAtUtc);
    }

    [Fact]
    public async Task AutoAdvanceUpdate_InRoundSummary_ArmsPerGrainTimerWithoutGlobalTickLoop()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", totalRounds: 3, "conn-host");
            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, roundId);

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Assert.Equal(RoomStatus.RoundSummary, state!.Status);
            Assert.False(state.AutoAdvanceEnabled);

            // AutoAdvance is disabled -> waiting with manual clock advance does not start Round 2
            time.Advance(TimeSpan.FromSeconds(30));
            await Task.Delay(350);
            Assert.Single(hub.GetByMethod("LoadTrack"));

            // Enabling AutoAdvance via the grain re-syncs RoomGrain's 250ms timer cleanly!
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 5000));
            await harness.Flow.CompleteScoreboardRevealAsync(room.RoomCode, hostId, room.HostToken);
            time.Advance(TimeSpan.FromSeconds(6));

            await EngineTestUtilities.WaitUntilAsync(() => hub.GetByMethod("LoadTrack").Count >= 2, TimeSpan.FromSeconds(5));
            Assert.Equal(2, state.CurrentRoundNumber);
            Assert.Equal(RoomStatus.Buffering, state.Status);
        }
    }
}
