using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Moderation;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Game;

[Collection(RoomEngineCollection.Name)]
public sealed class RoomModerationServiceTests(RoomEngineDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetTablesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Moderation_PublicIdScoreAdjustment_RecomputesRelativeAndClampsAtZeroFloor()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Mod Track 1", "Mod Track 1", "Mod Artist 1", null, "local", "/media/mod-1", 0, 60000),
            new SelectedTrack(Guid.NewGuid(), "Mod Track 2", "Mod Track 2", "Mod Artist 2", null, "local", "/media/mod-2", 0, 60000)
        ]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-mod-1");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "Mod Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Relative);

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        PlayerJoinResult aliceJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceMod", "conn-alice");
        PlayerJoinResult bobJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "BobMod", "conn-bob");

        // Cannot adjust scores before Round 1 starts
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoomModeration.AdjustPlayerScoreAsync(created.RoomCode, hostId, created.HostToken, aliceJoin.CallerPublicPlayerId, 1, 100));

        // Play Round 1: Alice solves quickly, Bob solves later -> Alice wins 1000 Relative pts, Bob gets scaled pts
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
        Guid roundId = state!.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        time.Advance(TimeSpan.FromSeconds(2));
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-alice");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-alice");

        time.Advance(TimeSpan.FromSeconds(30));
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, bobSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-bob");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, bobSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-bob");
        await harness.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // Searchable moderation roster exposes public playerId only (no playerSessionId property on DTO)
        Assert.Null(typeof(ModerationPlayerDto).GetProperty("PlayerSessionId"));
        ModerationRosterPageDto searchPage = await harness.RoomModeration.GetModerationRosterAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            search: "alice",
            page: 1,
            pageSize: 10);
        Assert.Equal(1, searchPage.TotalCount);
        ModerationPlayerDto aliceBefore = Assert.Single(searchPage.Players);
        Assert.Equal(aliceJoin.CallerPublicPlayerId, aliceBefore.PlayerId);
        Assert.Equal(1000, aliceBefore.TotalScore);

        // Huge negative delta clamps Alice's Round 1 score to 0 floor and immediately recomputes Bob to 1000 Relative pts!
        ModerationPlayerDto aliceClamped = await harness.RoomModeration.AdjustPlayerScoreAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            aliceJoin.CallerPublicPlayerId,
            gameRoundNumber: 1,
            deltaPoints: -9999,
            reason: "Penalty clamp test");
        Assert.Equal(0, aliceClamped.CurrentRoundScore);
        Assert.Equal(0, aliceClamped.TotalScore);

        ModerationRosterPageDto allAfterClamp = await harness.RoomModeration.GetModerationRosterAsync(created.RoomCode, hostId, created.HostToken);
        ModerationPlayerDto bobAfterClamp = allAfterClamp.Players.Single(p => p.PlayerId == bobJoin.CallerPublicPlayerId);
        Assert.Equal(1000, bobAfterClamp.TotalScore);

        // StandingsUpdated broadcast reached Host, Display, and Players
        RecordedBroadcast standingsBroadcast = Assert.Single(hub.GetByMethod("StandingsUpdated"));
        Assert.Contains(RoomDomainRules.HostGroup(created.RoomCode), standingsBroadcast.Target);
        Assert.Contains(RoomDomainRules.DisplayGroup(created.RoomCode), standingsBroadcast.Target);
        Assert.Contains(RoomDomainRules.PlayersGroup(created.RoomCode), standingsBroadcast.Target);

        // Positive adjustment lifts Alice back above Bob -> Alice becomes 1000 Relative pts again
        ModerationPlayerDto aliceBoosted = await harness.RoomModeration.AdjustPlayerScoreAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            aliceJoin.CallerPublicPlayerId,
            gameRoundNumber: 1,
            deltaPoints: 2000,
            reason: "Restore");
        Assert.Equal(2000, aliceBoosted.CurrentRoundScore);
        Assert.Equal(1000, aliceBoosted.TotalScore);
    }

    [Fact]
    public async Task Moderation_KickPlayer_EvictsBlocksSessionAndUserRejoinsAndUpdatesAllSolved()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 15, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Kick Track 1", "Kick Track 1", "Kick Artist 1", null, "local", "/media/kick-1", 0, 60000)
        ]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-kick-1");

        Guid hostId = Guid.NewGuid();
        Guid bobUserId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(hostId, "Kick Host", totalRounds: 2, connectionId: "conn-host");

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceStay", "conn-alice");
        PlayerJoinResult bobJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, bobUserId, "BobKick", "conn-bob");

        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
        Guid roundId = state!.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        // Alice solves both; Bob hasn't solved -> HaveAllActivePlayersSolved() is false
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-alice");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-alice");
        Assert.False(state.HaveAllActivePlayersSolved());

        // Host kicks Bob by public playerId
        await harness.RoomModeration.KickPlayerAsync(created.RoomCode, hostId, created.HostToken, bobJoin.CallerPublicPlayerId, "Disruptive");

        // 1. KickedFromRoom emitted to Bob's connection + removed from PlayersGroup
        RecordedBroadcast kickMsg = Assert.Single(hub.GetByMethod("KickedFromRoom"));
        Assert.Equal("client:conn-bob", kickMsg.Target);
        Assert.Equal("Removed from room", kickMsg.Args[1]);
        Assert.Contains(hub.GroupManager.Operations, op =>
            op.Action == "Remove" &&
            op.ConnectionId == "conn-bob" &&
            op.GroupName == RoomDomainRules.PlayersGroup(created.RoomCode));

        // 2. Immediately excluded from roster, leaderboards, and HaveAllActivePlayersSolved() becomes true!
        Assert.True(state.HaveAllActivePlayersSolved());
        ModerationRosterPageDto rosterAfter = await harness.RoomModeration.GetModerationRosterAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(1, rosterAfter.TotalCount);
        Assert.DoesNotContain(rosterAfter.Players, p => p.PlayerId == bobJoin.CallerPublicPlayerId);

        // 3. Rejoin blocked for same sessionId AND for a brand-new sessionId using Bob's registered userId
        InvalidOperationException sidEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "BobRetry", "conn-bob-2"));
        Assert.Equal("Removed from room", sidEx.Message);

        string freshSid = Guid.NewGuid().ToString("D");
        InvalidOperationException userEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, freshSid, bobUserId, "BobAltDevice", "conn-bob-3"));
        Assert.Equal("Removed from room", userEx.Message);
    }

    [Fact]
    public async Task Moderation_ScoreAdjustmentsAndKickBlocklist_PersistAndSurvivePostgresCrashRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid hostId = Guid.NewGuid();
        Guid bobUserId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES
                (@HostId, @HostSub, @HostEmail, 'PG Mod Host'),
                (@BobId, @BobSub, @BobEmail, 'PG Bob Kicked');
            """,
            new
            {
                HostId = hostId,
                HostSub = $"pg-mod-h-{hostId:N}",
                HostEmail = $"pg-mod-h-{hostId:N}@musically.test",
                BobId = bobUserId,
                BobSub = $"pg-mod-b-{bobUserId:N}",
                BobEmail = $"pg-mod-b-{bobUserId:N}@musically.test"
            });

        Guid t1 = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES (@TrackId, 'local', 'PG Mod Song', 'PG Mod Song', 'PG Mod Artist', '/media/pg-mod', 0, 60000, true);
            """,
            new { TrackId = t1 });

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        FakeHubContext hub1 = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 20, 0, TimeSpan.Zero));

        string roomCode;
        string hostToken;
        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        Guid alicePublicId;

        using (EngineTestHarness nodeA = pgStores.CreateHarness(
            hub1,
            time,
            "node-mod-pg-A"))
        {
            CreateRoomResultDto created = await nodeA.Lifecycle.CreateRoomAsync(
                hostId,
                "PG Mod Host",
                totalRounds: 2,
                connectionId: "conn-host-pg",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 1,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);
            roomCode = created.RoomCode;
            hostToken = created.HostToken;

            PlayerJoinResult aliceJoin = await nodeA.Membership.JoinRoomAsPlayerAsync(roomCode, aliceSid, null, "PGAlice", "conn-a");
            alicePublicId = aliceJoin.CallerPublicPlayerId;
            PlayerJoinResult bobJoin = await nodeA.Membership.JoinRoomAsPlayerAsync(roomCode, bobSid, bobUserId, "PG Bob Kicked", "conn-b");

            await nodeA.StartNextRoundWithStageAsync(roomCode, hostId, hostToken);
            Guid roundId = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
            await nodeA.Playback.ConfirmPlaybackStartedAsync(roomCode, hostId, hostToken, roundId);

            // Adjust Alice +350 in active Round 1, and Kick Bob
            await nodeA.RoomModeration.AdjustPlayerScoreAsync(roomCode, hostId, hostToken, alicePublicId, 1, 350, "Bonus");
            await nodeA.RoomModeration.KickPlayerAsync(roomCode, hostId, hostToken, bobJoin.CallerPublicPlayerId, "Rule violation");
            await nodeA.DrainEventSinkAsync();
        }

        // Verify Postgres audit rows persisted cleanly
        int auditCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM room_score_adjustments WHERE room_code = @RoomCode AND delta_points = 350;",
            new { RoomCode = roomCode });
        Assert.Equal(1, auditCount);

        int kickCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM room_kicked_players WHERE room_code = @RoomCode AND user_id = @BobId;",
            new { RoomCode = roomCode, BobId = bobUserId });
        Assert.Equal(1, kickCount);

        // Simulate crash -> Node B recovers room with adjusted scores AND persisted kick blocklist
        await conn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '30 seconds' WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });

        FakeHubContext hub2 = new();
        using EngineTestHarness nodeB = pgStores.CreateHarness(
            hub2,
            time,
            "node-mod-pg-B");

        await nodeB.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        ModerationRosterPageDto recoveredRoster = await nodeB.RoomModeration.GetModerationRosterAsync(roomCode, hostId, hostToken);
        ModerationPlayerDto recoveredAlice = Assert.Single(recoveredRoster.Players);
        Assert.Equal(alicePublicId, recoveredAlice.PlayerId);
        Assert.Equal(350, recoveredAlice.TotalScore);
        Assert.Equal(350, recoveredAlice.CurrentRoundScore);

        // Bob remains blocked across node crash for both old sessionId and fresh sessionId with same userId
        InvalidOperationException ex1 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nodeB.Membership.JoinRoomAsPlayerAsync(roomCode, bobSid, null, "PG Bob Retry", "conn-b2"));
        Assert.Equal("Removed from room", ex1.Message);

        InvalidOperationException ex2 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nodeB.Membership.JoinRoomAsPlayerAsync(roomCode, Guid.NewGuid().ToString("D"), bobUserId, "PG Bob New Browser", "conn-b3"));
        Assert.Equal("Removed from room", ex2.Message);
    }

    [Fact]
    public void GameHub_Slice3ModerationMethods_AllEnforceAuthorize()
    {
        Type hubType = typeof(GameHub);
        string[] moderationMethods =
        [
            nameof(GameHub.GetModerationRoster),
            nameof(GameHub.AdjustPlayerScore),
            nameof(GameHub.KickPlayer)
        ];

        foreach (string methodName in moderationMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    [Fact]
    public void ModerationDecisions_BuildRosterPage_FiltersCaseInsensitivelyAndClampsPages()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        DateTimeOffset now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("MOD1", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 2)
        {
            CurrentGameRoundNumber = 1
        };

        state.PlayersBySessionId["s1"] = new RoomPlayerState { PlayerSessionId = "s1", PublicPlayerId = Guid.NewGuid(), DisplayName = "AlphaCat", LastSeenUtc = now, TotalScore = 300 };
        state.PlayersBySessionId["s2"] = new RoomPlayerState { PlayerSessionId = "s2", PublicPlayerId = Guid.NewGuid(), DisplayName = "BravoDog", LastSeenUtc = now, TotalScore = 500 };
        state.PlayersBySessionId["s3"] = new RoomPlayerState { PlayerSessionId = "s3", PublicPlayerId = Guid.NewGuid(), DisplayName = "alphaWolf", LastSeenUtc = now, TotalScore = 100 };

        ModerationRosterPageDto filtered = ModerationDecisions.BuildRosterPage(
            state, hostId, hostToken, search: "ALPHA", page: 99, pageSize: 1);

        Assert.Equal(2, filtered.TotalCount);
        Assert.Equal(2, filtered.TotalPages);
        Assert.Equal(2, filtered.Page);
        ModerationPlayerDto secondAlpha = Assert.Single(filtered.Players);
        Assert.Equal("alphaWolf", secondAlpha.DisplayName);
    }

    [Fact]
    public void ModerationDecisions_DecideAdjustScore_RejectsFutureOrNonPositiveRoundNumber()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        RoomRuntimeState state = new("MOD2", hostId, "Host", SecurityGuards.HashHostToken(hostToken), 3)
        {
            CurrentGameRoundNumber = 1
        };
        RoomPlayerState player = new()
        {
            PlayerSessionId = "s1",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "Target",
            LastSeenUtc = DateTimeOffset.UtcNow
        };
        state.PlayersBySessionId["s1"] = player;

        Assert.Throws<InvalidOperationException>(() => ModerationDecisions.DecideAdjustScore(
            state, hostId, hostToken, player.PublicPlayerId, gameRoundNumber: 0, deltaPoints: 50, normalizedReason: null));
        Assert.Throws<InvalidOperationException>(() => ModerationDecisions.DecideAdjustScore(
            state, hostId, hostToken, player.PublicPlayerId, gameRoundNumber: 2, deltaPoints: 50, normalizedReason: null));
    }
}
