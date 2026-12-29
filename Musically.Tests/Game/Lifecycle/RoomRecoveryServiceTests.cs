using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Game.Replay;
using Musically.API.Gateways;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Game;

[Collection(RoomEngineCollection.Name)]
public sealed class RoomRecoveryServiceTests(RoomEngineDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetTablesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CrashRecovery_ClaimsStaleRoomFromPostgres_ReconstructsState_AndSyncsClients()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        // Seed host + track + room + active round + players + 1 solve in Postgres
        Guid hostUserId = Guid.NewGuid();
        Guid trackId = Guid.NewGuid();
        string roomCode = "RECOV1";
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        Guid roundId = Guid.NewGuid();
        string p1Sid = Guid.NewGuid().ToString("D");
        string p2Sid = Guid.NewGuid().ToString("D");

        DateTimeOffset now = new(2026, 12, 2, 18, 0, 0, TimeSpan.Zero);
        DateTimeOffset startedAt = now.AddSeconds(-15);
        DateTimeOffset staleHeartbeat = now.AddSeconds(-10); // > 5s stale

        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, 'sub-recov', 'host@recov.test', 'Host Recov');

                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, album_art_url, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', 'Midnight Skyline (Radio Edit)', 'Midnight Skyline', 'Sample Quartet', 'https://cdn.test/art.jpg', '/media/track1', 0, 30000, true);

                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, current_round_number, total_rounds, owner_instance_id, heartbeat_utc)
                VALUES (@RoomCode, @UserId, 'Host Recov', @HostTokenHash, 'Playing', 1, 10, 'dead-node-1', @StaleHeartbeat);

                INSERT INTO rounds (round_id, room_code, round_number, track_id, reveal_seed, started_at_utc)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, 12345, @StartedAt);

                INSERT INTO room_players (room_code, player_session_id, display_name, total_score, is_connected)
                VALUES
                    (@RoomCode, @P1Sid, 'Solver One', 575, true),
                    (@RoomCode, @P2Sid, 'Pending Two', 0, true);

                INSERT INTO round_results (round_id, room_code, round_number, track_id, player_session_id, solve_target, points_awarded, solve_time_ms)
                VALUES
                    (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'title', 300, 10000),
                    (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'artist', 275, 11000);
                """,
                new
                {
                    UserId = hostUserId,
                    TrackId = trackId,
                    RoomCode = roomCode,
                    HostTokenHash = hostTokenHash,
                    StaleHeartbeat = staleHeartbeat.UtcDateTime,
                    RoundId = roundId,
                    StartedAt = startedAt.UtcDateTime,
                    P1Sid = p1Sid,
                    P2Sid = p2Sid
                });
        }

        // (Use wall-clock stale timestamp relative to DateTimeOffset.UtcNow!)
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            DateTime realStale = DateTime.UtcNow.AddSeconds(-15);
            DateTime realStarted = DateTime.UtcNow.AddSeconds(-15);
            await conn.ExecuteAsync(
                """
                UPDATE rooms SET heartbeat_utc = @RealStale WHERE room_code = @RoomCode;
                UPDATE rounds SET started_at_utc = @RealStarted WHERE round_id = @RoundId;
                """,
                new { RealStale = realStale, RealStarted = realStarted, RoomCode = roomCode, RoundId = roundId });
        }

        // Seed the authoritative event stream (no snapshot) that the grain hydrates on wake.
        DateTimeOffset eventStartedAt = DateTimeOffset.UtcNow.AddSeconds(-15);
        SelectedTrack track = new(
            trackId,
            "Midnight Skyline (Radio Edit)",
            "Midnight Skyline",
            "Sample Quartet",
            "https://cdn.test/art.jpg",
            "local",
            "/media/track1",
            0,
            30000);
        RoomOptionsDto eventOptions = new(
            new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
            new RevealRulesDto(),
            new MatchingRulesDto(),
            new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
            AutoAdvanceEnabled: false,
            SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs);
        RoomRoundPlanSpec eventPlan = new(1, "local", null, null, 1, 1, false, [trackId], [trackId]);

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        await SeedEventStreamAsync(pgStores.RoomEvents, roomCode,
        [
            (new RoomCreatedEvent(hostUserId, "Host Recov", hostTokenHash, 10, 1, eventOptions, null, null, "local", null, [trackId], [eventPlan], [track]), eventStartedAt.AddSeconds(-1)),
            (new PlayerJoinedEvent(p1Sid, Guid.NewGuid(), null, "Solver One", 0), eventStartedAt),
            (new PlayerJoinedEvent(p2Sid, Guid.NewGuid(), null, "Pending Two", 0), eventStartedAt),
            (new RoundStartedEvent(roundId, 1, 1, 1, track, 12345), eventStartedAt),
            (new PlaybackStartedEvent(roundId), eventStartedAt),
            (new PlaybackDriftAdjustedEvent(roundId, 14800, 0), eventStartedAt.AddSeconds(14)),
            (new PartSolvedEvent(roundId, 1, p1Sid, Guid.NewGuid(), null, "Solver One", RevealTarget.Title, 10000, 300, 1), eventStartedAt.AddSeconds(10)),
            (new PartSolvedEvent(roundId, 1, p1Sid, Guid.NewGuid(), null, "Solver One", RevealTarget.Artist, 11000, 275, 2), eventStartedAt.AddSeconds(11))
        ]);

        FakeHubContext hub = new();
        using EngineTestHarness recoveryHarness = pgStores.CreateHarness(
            hub,
            TimeProvider.System,
            "live-node-2");

        await recoveryHarness.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        // Verify ownership claimed in Postgres and runtime state reconstructed
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            string? owner = await conn.ExecuteScalarAsync<string>(
                "SELECT owner_instance_id FROM rooms WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            Assert.Equal("live-node-2", owner);
        }

        Assert.True(recoveryHarness.TryGetRoomState(roomCode, out RoomRuntimeState? recoveredState));
        Assert.Equal(RoomStatus.Playing, recoveredState!.Status);
        Assert.NotEmpty(hub.GetByMethod("RevealCharacters")); // Catch-up deltas emitted

        // Reconnecting player gets live masks, elapsedMs, solved title & artist flags, and ZERO Host playback secrets
        PlayerJoinResult p1Sync = await recoveryHarness.Membership.JoinRoomAsPlayerAsync(roomCode, p1Sid, null, "Solver One", "conn-p1");
        Assert.Equal(roundId, p1Sync.Snapshot.CurrentRoundId);
        Assert.True(p1Sync.Snapshot.HasSolvedTitle);
        Assert.True(p1Sync.Snapshot.HasSolvedArtist);
        Assert.Equal(575, p1Sync.Snapshot.CallerTotalScore);
        Assert.True(p1Sync.Snapshot.ElapsedMs >= 14000);
        Assert.Null(p1Sync.Snapshot.HostPlaybackUri);
        Assert.Null(p1Sync.Snapshot.HostPlaybackProvider);

        // Reconnecting host gets HostPlaybackUri & offsets
        RoomSyncSnapshotDto hostSync = await recoveryHarness.Membership.JoinRoomAsHostAsync(roomCode, hostToken, hostUserId, "conn-host");
        Assert.Equal("/media/track1", hostSync.HostPlaybackUri);
        Assert.Equal("local", hostSync.HostPlaybackProvider);
        Assert.Equal(14800, hostSync.HostLastKnownAudioOffsetMs);
    }

    [Fact]
    public async Task ImmediateRestartRecovery_HydratesColdShellEvenWhenHostReconnectsBeforeFirstHeartbeatSweep()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        Guid hostUserId = Guid.NewGuid();
        Guid trackId = Guid.NewGuid();
        string roomCode = "RUSH01";
        string hostTokenHash = SecurityGuards.HashHostToken(SecurityGuards.GenerateHostToken());
        Guid roundId = Guid.NewGuid();
        string p1Sid = Guid.NewGuid().ToString("D");

        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, 'sub-rush', 'host@rush.test', 'Host Rush');

                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', 'Golden Hour Drive', 'Golden Hour Drive', 'The Neon Pines', '/media/rush1', 0, 60000, true);

                -- Same owner_instance_id and brand-new heartbeat_utc (< 5s stale!) simulating immediate container restart
                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, current_round_number, total_rounds, owner_instance_id, heartbeat_utc)
                VALUES (@RoomCode, @UserId, 'Host Rush', @HostTokenHash, 'Playing', 1, 10, 'same-container-id', now());

                INSERT INTO rounds (round_id, room_code, round_number, track_id, reveal_seed, started_at_utc)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, 999, now() - interval '10 seconds');

                INSERT INTO room_players (room_code, player_session_id, display_name, total_score, is_connected)
                VALUES (@RoomCode, @P1Sid, 'Fast Rejoiner', 450, true);

                INSERT INTO round_results (round_id, room_code, round_number, track_id, player_session_id, solve_target, points_awarded, solve_time_ms)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'artist', 450, 10000);
                """,
                new { UserId = hostUserId, TrackId = trackId, RoomCode = roomCode, HostTokenHash = hostTokenHash, RoundId = roundId, P1Sid = p1Sid });
        }

        // Seed the authoritative event stream (no snapshot) that the grain hydrates on wake.
        DateTimeOffset eventStartedAt = DateTimeOffset.UtcNow.AddSeconds(-10);
        SelectedTrack track = new(
            trackId,
            "Golden Hour Drive",
            "Golden Hour Drive",
            "The Neon Pines",
            null,
            "local",
            "/media/rush1",
            0,
            60000);
        RoomOptionsDto eventOptions = new(
            new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
            new RevealRulesDto(),
            new MatchingRulesDto(),
            new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
            AutoAdvanceEnabled: false,
            SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs);
        RoomRoundPlanSpec eventPlan = new(1, "local", null, null, 1, 1, false, [trackId], [trackId]);

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        await SeedEventStreamAsync(pgStores.RoomEvents, roomCode,
        [
            (new RoomCreatedEvent(hostUserId, "Host Rush", hostTokenHash, 10, 1, eventOptions, null, null, "local", null, [trackId], [eventPlan], [track]), eventStartedAt.AddSeconds(-1)),
            (new PlayerJoinedEvent(p1Sid, Guid.NewGuid(), null, "Fast Rejoiner", 0), eventStartedAt),
            (new RoundStartedEvent(roundId, 1, 1, 1, track, 999), eventStartedAt),
            (new PlaybackStartedEvent(roundId), eventStartedAt),
            (new PlaybackDriftAdjustedEvent(roundId, 10000, 0), eventStartedAt.AddSeconds(9)),
            (new PartSolvedEvent(roundId, 1, p1Sid, Guid.NewGuid(), null, "Fast Rejoiner", RevealTarget.Artist, 10000, 450, 1), eventStartedAt.AddSeconds(9))
        ]);

        using EngineTestHarness restartedHarness = pgStores.CreateHarness(
            new FakeHubContext(),
            TimeProvider.System,
            "same-container-id");

        // Host recovers BEFORE the first heartbeat sweep -> the grain hydrates the round from the event stream immediately.
        (CreateRoomResultDto creds, RoomSyncSnapshotDto earlySnap) = await restartedHarness.Membership.RecoverHostTokenAsync(roomCode, hostUserId, "conn-host-rush");
        Assert.Equal(roundId, earlySnap.CurrentRoundId);

        // First startup recovery sweep claims same-container-id immediately AND hydrates the hollow shell!
        await restartedHarness.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.True(restartedHarness.TryGetRoomState(roomCode, out RoomRuntimeState? hydrated));
        Assert.NotNull(hydrated!.CurrentRound);
        Assert.Equal(roundId, hydrated.CurrentRound.RoundId);
        Assert.True(hydrated.SolvedArtistPlayers.ContainsKey(p1Sid));

        // Subsequent SyncPlaybackTime with the recovered token & roundId succeeds cleanly
        await restartedHarness.Playback.SyncPlaybackTimeAsync(roomCode, hostUserId, creds.HostToken, roundId, 11000);
    }

    [Fact]
    public async Task PostgresHierarchyAndRecovery_PersistsRoundPlansPerRoundScoresAndRecoversState()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid t1 = Guid.NewGuid();
        Guid t2 = Guid.NewGuid();
        Guid t3 = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES
                (@t1, 'local', 'PG Song One', 'PG Song One', 'PG Band One', '/media/pg1', 0, 30000, true),
                (@t2, 'local', 'PG Song Two', 'PG Song Two', 'PG Band Two', '/media/pg2', 0, 30000, true),
                (@t3, 'local', 'PG Song Three', 'PG Song Three', 'PG Band Three', '/media/pg3', 0, 30000, true);
            """, new { t1, t2, t3 });

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        FakeHubContext hub1 = new();
        using EngineTestHarness node1Harness = pgStores.CreateHarness(hub1, time, "pg-node-1");

        Guid hostId = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@hostId, @sub, @email, 'PG Host');
            """, new { hostId, sub = $"pg-sub-{hostId:N}", email = $"pg-{hostId:N}@musically.test" });

        CreateRoomHierarchyOptions hierarchy = new(
            SongsPerRound: 2,
            ScoringMode: ScoringMode.Relative,
            RoundPlans:
            [
                new RoomRoundPlanSpec(1, "local", "pl-1", "90s Rock", 2, 2, false, [t1, t2]),
                new RoomRoundPlanSpec(2, "local", "pl-2", "2000s Pop", 2, 1, true, [t3]),
            ]);

        CreateRoomResultDto room = await pgStores.RoomCreation.CreateRoomAsync(
            hostId,
            "PG Host",
            totalRounds: 2,
            ownerInstanceId: "pg-node-1",
            providerType: "local",
            externalPlaylistId: "pl-1",
            playlistTrackIds: [t1, t2],
            hierarchyOptions: hierarchy);

        SelectedTrack st1 = new(t1, "PG Song One", "PG Song One", "PG Band One", null, "local", "/media/pg1", 0, 30000);
        SelectedTrack st2 = new(t2, "PG Song Two", "PG Song Two", "PG Band Two", null, "local", "/media/pg2", 0, 30000);
        SelectedTrack st3 = new(t3, "PG Song Three", "PG Song Three", "PG Band Three", null, "local", "/media/pg3", 0, 30000);

        // Seed the grain's authoritative state so subsequent joins and rounds hydrate from events, not a DB blob.
        await node1Harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).InitializeCreatedRoomAsync(
            new InitializeCreatedRoomRequest(
                room.RoomCode,
                hostId,
                "PG Host",
                SecurityGuards.HashHostToken(room.HostToken),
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
                room.DisplayToken!,
                SecurityGuards.HashHostToken(room.DisplayToken!),
                "local",
                "pl-1",
                [t1, t2],
                hierarchy.RoundPlans!,
                [st1, st2, st3],
                time.GetUtcNow(),
                "conn-host-1"));
        string aliceSid = Guid.NewGuid().ToString("D");
        await node1Harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "AlicePG", "conn-alice");

        // Play Round 1 (2 songs) on Node 1 -> completes Round 1 & persists game_round_player_scores
        for (int s = 1; s <= 2; s++)
        {
            await node1Harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
            await node1Harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            Assert.True(node1Harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? s1));
            string title = s1!.CurrentRound!.CleanTitle;
            string artist = s1.CurrentRound.ArtistName;
            await node1Harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, title, connectionId: "conn-alice");
            await node1Harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, artist, connectionId: "conn-alice");
            await node1Harness.ProcessTickAsync();
        }

        // Start Round 2 Song 1 on Node 1, then simulate Node 1 crash (> 6s stale heartbeat)
        await node1Harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
        Guid r2s1 = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
        await node1Harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r2s1);
        await node1Harness.DrainEventSinkAsync();
        await conn.ExecuteAsync("UPDATE rooms SET heartbeat_utc = now() - interval '10 seconds' WHERE room_code = @RoomCode;", new { room.RoomCode });

        // Node 2 claims & reconstructs full hierarchy state + round_plans + RoundScoresByRound[1]
        FakeHubContext hub2 = new();
        using EngineTestHarness node2Harness = pgStores.CreateHarness(hub2, time, "pg-node-2");
        await node2Harness.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.True(node2Harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? recovered));
        Assert.Equal(2, recovered!.CurrentGameRoundNumber);
        Assert.Equal(1, recovered.CurrentSongNumber);
        Assert.Equal(ScoringMode.Relative, recovered.ScoringMode);
        Assert.Equal(2, recovered.RoundPlans.Count);
        Assert.True(recovered.RoundPlans[1].IsCappedToPlaylist);
        Assert.Equal(1, recovered.RoundPlans[1].EffectiveSongsCount);
        Assert.Equal(1000, recovered.PlayersBySessionId[aliceSid].TotalScore);
        Assert.True(recovered.PlayersBySessionId[aliceSid].RoundScoresByRound.ContainsKey(1));
    }

    [Fact]
    public async Task RoomGrain_FinishedRoomWithZeroConnections_DeactivatesOnIdle_AndServesReplayFromEvents()
    {
        if (fixture.DataSource is null) return;
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(
                Guid.NewGuid(),
                "Idle Free",
                "Idle Free",
                "Grain Quartet",
                null,
                "local",
                "/media/idle-free",
                0,
                30000)
        ]);
        using Musically.API.Persistence.Projectors.RoomEventPersistenceHostedService eventSink = new(stores.RoomEvents, stores.Projector);
        await eventSink.StartAsync(CancellationToken.None);

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-idle",
            roomEventStore: stores.RoomEvents,
            roomEventSink: eventSink);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
            hostId, "IdleHost", totalRounds: 1, "conn-host");
        string playerSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, playerSid, null, "Alice", "conn-p1");

        await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
        await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, roundId);
        await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).FinishGameAsync(hostId, room.HostToken, allowAutoAdvance: false);
        await eventSink.DrainAsync(CancellationToken.None);

        Assert.True(harness.ActiveRooms.IsActive(room.RoomCode));

        // Disconnect all connections -> grain requests DeactivateOnIdle and unregisters cleanly
        await harness.Presence.HandleDisconnectAsync("conn-p1");
        await harness.Presence.HandleDisconnectAsync("conn-host");
        if (harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? finishedState) && finishedState is not null)
        {
            finishedState.DisplayConnectionIds.Remove("conn-stage-test");
        }
        await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode)
            .HandleDisconnectAsync(ConnectionRole.Display, null, "conn-stage-test");

        await EngineTestUtilities.WaitUntilAsync(() => !harness.ActiveRooms.IsActive(room.RoomCode), TimeSpan.FromSeconds(5));
        Assert.False(harness.TryGetRoomState(room.RoomCode, out _));

        // Finished replay remains fully servable from event log after grain deactivation
        RoomReplayLookupOutcome replayOutcome = await harness.Replay.GetReplayAsync(room.RoomCode);
        Musically.API.Contracts.Replay.GameTapeReplayDto replay =
            Assert.IsType<Musically.API.Contracts.Replay.GameTapeReplayDto>(replayOutcome.Value);
        Assert.Equal(room.RoomCode, replay.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);

        await eventSink.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task RoomGrain_HeartbeatTimer_UpdatesHeartbeatOnlyWhileActiveInGame()
    {
        if (fixture.DataSource is null) return;
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 18, 10, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(
                Guid.NewGuid(),
                "Pulse Track",
                "Pulse Track",
                "Heartbeat Duo",
                null,
                "local",
                "/media/pulse",
                0,
                30000)
        ]);

        TaskCompletionSource<string> heartbeatObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        InterceptingLifecycleStore lifecycleStore = new(
            stores.RoomLifecycle,
            onHeartbeat: (codes, instanceId) =>
            {
                if (codes.Count > 0)
                {
                    heartbeatObserved.TrySetResult($"{instanceId}:{string.Join(",", codes)}");
                }
            });

        FakeHubContext hub = new();
        using EngineTestHarness harness = EngineTestHarness.Create(
            stores.RoomCreation,
            stores.RoomMembership,
            stores.RoomRoster,
            stores.RoundStore,
            lifecycleStore,
            stores.Moderation,
            stores.PlayerPresence,
            stores.RoomRecovery,
            hub,
            time,
            "node-hb",
            roomEventStore: stores.RoomEvents);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", totalRounds: 1, "conn-host");

        // Lobby should NOT trigger active-game heartbeat persistence.
        await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).PublishHeartbeatIfActiveAsync();
        Assert.False(heartbeatObserved.Task.IsCompleted);

        // Once Playing, per-grain heartbeat persists heartbeat_utc for this room cleanly.
        await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        string pulse = await heartbeatObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal($"node-hb:{room.RoomCode}", pulse);
    }

    private static async Task SeedEventStreamAsync(
        IRoomEventStore store,
        string roomCode,
        IReadOnlyList<(RoomEvent Payload, DateTimeOffset OccurredAtUtc)> events)
    {
        long seq = 0;
        List<PersistedRoomEventRecord> records = new(events.Count);
        foreach ((RoomEvent payload, DateTimeOffset occurredAtUtc) in events)
        {
            (string eventType, string payloadJson) = RoomEventSerializer.SerializePayload(payload);
            records.Add(new PersistedRoomEventRecord(
                roomCode,
                ++seq,
                eventType,
                RoomEventEnvelope.CurrentSchemaVersion,
                payloadJson,
                occurredAtUtc));
        }

        await store.AppendEventsAsync(records);
    }

    private sealed class InterceptingLifecycleStore(
        IRoomLifecycleStore inner,
        Action<IReadOnlyCollection<string>, string> onHeartbeat) : IRoomLifecycleStore
    {
        public Task UpdateRoomOptionsAsync(RoomOptionsPersistenceRequest request, CancellationToken cancellationToken = default) =>
            inner.UpdateRoomOptionsAsync(request, cancellationToken);

        public Task UpdateHeartbeatAsync(string roomCode, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            onHeartbeat([roomCode], ownerInstanceId);
            return inner.UpdateHeartbeatAsync(roomCode, ownerInstanceId, cancellationToken);
        }

        public Task UpdateHeartbeatsAsync(IReadOnlyCollection<string> roomCodes, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            onHeartbeat(roomCodes, ownerInstanceId);
            return inner.UpdateHeartbeatsAsync(roomCodes, ownerInstanceId, cancellationToken);
        }

        public Task UpdateDisplayTokenHashAsync(string roomCode, string displayTokenHash, CancellationToken cancellationToken = default) =>
            inner.UpdateDisplayTokenHashAsync(roomCode, displayTokenHash, cancellationToken);

        public Task FinishRoomAsync(string roomCode, CancellationToken cancellationToken = default) =>
            inner.FinishRoomAsync(roomCode, cancellationToken);

        public Task<RoomStatus?> GetRoomStatusAsync(string roomCode, CancellationToken cancellationToken = default) =>
            inner.GetRoomStatusAsync(roomCode, cancellationToken);

        public Task<IReadOnlyList<string>> GetOpenRoomCodesByHostAsync(Guid hostUserId, CancellationToken cancellationToken = default) =>
            inner.GetOpenRoomCodesByHostAsync(hostUserId, cancellationToken);
    }
}
