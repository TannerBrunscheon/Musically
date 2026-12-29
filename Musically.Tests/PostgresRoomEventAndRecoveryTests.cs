using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

[Collection(nameof(RoundPersistenceCollection))]
public sealed class PostgresRoomEventAndRecoveryTests(RoundPersistenceDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void RoomEventSerializer_RedactsPlainDisplayTokenBeforePersistence()
    {
        RoomCreatedEvent created = new(
            Guid.NewGuid(),
            "Host",
            "host-hash",
            TotalRounds: 1,
            SongsPerRound: 1,
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs),
            DisplayToken: "secret-plain-display-token",
            DisplayTokenHash: "display-hash",
            ProviderType: "local",
            ExternalPlaylistId: null,
            PlaylistTrackIds: null,
            RoundPlans: []);

        (string eventType, string payloadJson) = RoomEventSerializer.SerializePayload(created);
        Assert.Equal(nameof(RoomCreatedEvent), eventType);
        Assert.DoesNotContain("secret-plain-display-token", payloadJson, StringComparison.Ordinal);

        RoomEvent roundTrip = RoomEventSerializer.DeserializePayload(eventType, payloadJson);
        RoomCreatedEvent restored = Assert.IsType<RoomCreatedEvent>(roundTrip.Value);
        Assert.Null(restored.DisplayToken);
        Assert.Equal("display-hash", restored.DisplayTokenHash);
    }

    [Fact]
    public async Task StrictHotPath_ZeroSyncEventStoreCallsDuringSubmitGuessAndTick_FlushesAsyncOnDrain()
    {
        if (fixture.DataSource is null) return;
        (EngineTestHarness harness, FakeHubContext _, StrictHotPathStoreSet store, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource);

        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 1, "conn-host");
            string playerSid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, playerSid, null, "Player1", "conn-p1");

            await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
            Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
            Guid roundId = state!.CurrentRound!.RoundId;
            await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

            // Enable strict zero-DB-I/O firewall across hot paths
            int callsBeforeHotPath = store.CallCount;
            store.FailOnAnyCall = true;
            time.Advance(TimeSpan.FromSeconds(4));
            await harness.ProcessTickAsync();
            await harness.Guessing.SubmitGuessAsync(created.RoomCode, playerSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(created.RoomCode, playerSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-p1");
            Assert.Equal(callsBeforeHotPath, store.CallCount);

            // Disable firewall and flush async bounded channel
            store.FailOnAnyCall = false;
            await store.RoomEventSink.DrainAsync();

            RoomEventTailResult persisted = await store.RoomEvents.LoadSnapshotAndTailAsync(created.RoomCode);
            IReadOnlyList<PersistedRoomEventRecord> allEvents = await store.RoomEvents.LoadAllEventsAsync(created.RoomCode);
            Assert.NotNull(persisted.Snapshot);
            Assert.NotEmpty(allEvents);
            Assert.DoesNotContain(allEvents, e => e.EventType == nameof(CharRevealedEvent));
            Assert.Contains(allEvents, e => e.EventType == nameof(PartSolvedEvent));
        }
    }

    [Fact]
    public async Task RecoveryService_ReconstructsFromSnapshotAndTailEvents_WithCatchUpReveals()
    {
        if (fixture.DataSource is null) return;
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        SelectedTrack track = new(
            Guid.NewGuid(),
            "Neon Highway (Mix)",
            "Neon Highway",
            "Synthwave Band",
            null,
            "local",
            "/media/neon.mp3",
            0,
            60_000);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync([track]);
        using Musically.API.Persistence.Projectors.RoomEventPersistenceHostedService eventSink = new(stores.RoomEvents, stores.Projector);

        string roomCode;
        Guid hostId = Guid.NewGuid();
        string playerSid = Guid.NewGuid().ToString("D");

        using (EngineTestHarness origin = stores.CreateHarness(
            new FakeHubContext(),
            time,
            "node-origin",
            roomEventStore: stores.RoomEvents,
            roomEventSink: eventSink))
        {
            CreateRoomResultDto created = await origin.Lifecycle.CreateRoomAsync(hostId, "OriginHost", 1, "conn-host");
            roomCode = created.RoomCode;
            await origin.Membership.JoinRoomAsPlayerAsync(roomCode, playerSid, null, "Reborn", "conn-p1");
            await origin.StartNextRoundWithStageAsync(roomCode, hostId, created.HostToken);
            Assert.True(origin.TryGetRoomState(roomCode, out RoomRuntimeState? live));
            Guid roundId = live!.CurrentRound!.RoundId;
            await origin.Playback.ConfirmPlaybackStartedAsync(roomCode, hostId, created.HostToken, roundId);

            // Partial solve after RoundStarted snapshot so tail contains PlaybackStarted + PartSolved
            time.Advance(TimeSpan.FromSeconds(15));
            await origin.Guessing.SubmitGuessAsync(roomCode, playerSid, roundId, "Neon Highway", connectionId: "conn-p1");

            // Drain async writer to persist snapshot + tail
            await eventSink.DrainAsync();
        }

        // Simulate new replica reclaiming stale room (expire heartbeat in DB)
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = @HeartbeatUtc WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode, HeartbeatUtc = time.GetUtcNow().AddSeconds(-15).UtcDateTime });
        }

        FakeHubContext takeoverHub = new();
        InterceptingRecoveryStore claimStub = new(
            stores.RoomRecovery,
            (owner, _, _, _) => Task.FromResult<IReadOnlyList<string>>([roomCode]));

        using EngineTestHarness takeover = stores.CreateHarness(
            takeoverHub,
            time,
            "node-takeover",
            recoveryStoreOverride: claimStub);

        // Advance clock 5s during crash outage -> catch-up reveals should be applied and broadcast
        time.Advance(TimeSpan.FromSeconds(5));
        await takeover.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.True(takeover.TryGetRoomState(roomCode, out RoomRuntimeState? recoveredState));
        Assert.Equal(RoomStatus.Playing, recoveredState!.Status);
        Assert.True(recoveredState.PlayersBySessionId.TryGetValue(playerSid, out RoomPlayerState? player));
        Assert.True(player!.CurrentSongScore > 0);
        Assert.Single(recoveredState.SolvedTitlePlayers);
        Assert.Empty(recoveredState.SolvedArtistPlayers);
        Assert.Equal(time.GetUtcNow(), recoveredState.HostDisconnectedAtUtc);
        Assert.True(recoveredState.RevealedIndices.Count > 0 || recoveredState.RevealedArtistIndices.Count > 0);
        Assert.Contains(takeoverHub.Broadcasts, b => b.Method == "RevealCharacters");
    }

    [Fact]
    public async Task PostgresRoomEventStore_V11AppendIdempotency_MonotonicSnapshot_AndCrashRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string _) = await fixture.CreateHostAndRoomAsync("PgEventHost");
        PostgresRoomEventStore eventStore = new(fixture.DataSource);
        DateTimeOffset t0 = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

        RoomCreatedEvent created = new(
            hostUserId,
            "PgEventHost",
            "host-hash",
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
            "plain-secret",
            "display-hash",
            "local",
            null,
            null,
            []);

        (_, string createdJson) = RoomEventSerializer.SerializePayload(created);
        PersistedRoomEventRecord e1 = new(roomCode, 1, nameof(RoomCreatedEvent), 1, createdJson, t0);
        PersistedRoomEventRecord e2 = new(
            roomCode,
            2,
            nameof(PlayerJoinedEvent),
            1,
            RoomEventSerializer.SerializePayload(new PlayerJoinedEvent("sid-pg-1", Guid.NewGuid(), null, "PgPlayer", 0)).PayloadJson,
            t0.AddSeconds(1));
        PersistedRoomEventRecord e3 = new(
            roomCode,
            3,
            nameof(DisplayJoinedEvent),
            1,
            RoomEventSerializer.SerializePayload(new DisplayJoinedEvent()).PayloadJson,
            t0.AddSeconds(2));

        // Append twice -> ON CONFLICT (room_code, seq) DO NOTHING
        await eventStore.AppendEventsAsync([e1, e2, e3]);
        await eventStore.AppendEventsAsync([e1, e2]);

        IReadOnlyList<PersistedRoomEventRecord> all = await eventStore.LoadAllEventsAsync(roomCode);
        Assert.Equal(3, all.Count);
        Assert.DoesNotContain("plain-secret", all[0].PayloadJson, StringComparison.Ordinal);

        // Snapshot upsert is strictly monotonic (higher seq kept, stale seq ignored)
        RoomRuntimeState snapState = RoomEventStream.Replay(
        [
            new RoomEventEnvelope(1, roomCode, t0, 1, created),
            new RoomEventEnvelope(2, roomCode, t0.AddSeconds(1), 1, new PlayerJoinedEvent("sid-pg-1", Guid.NewGuid(), null, "PgPlayer", 0))
        ]);
        string snap2Json = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(snapState));
        string staleSnap1Json = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(snapState));

        await eventStore.UpsertSnapshotAsync(new PersistedRoomSnapshotRecord(roomCode, 2, RoomRuntimeSnapshot.CurrentSchemaVersion, snap2Json, t0.AddSeconds(1)));
        await eventStore.UpsertSnapshotAsync(new PersistedRoomSnapshotRecord(roomCode, 1, RoomRuntimeSnapshot.CurrentSchemaVersion, staleSnap1Json, t0));

        RoomEventTailResult tail = await eventStore.LoadSnapshotAndTailAsync(roomCode);
        Assert.NotNull(tail.Snapshot);
        Assert.Equal(2, tail.Snapshot!.Seq);
        PersistedRoomEventRecord onlyTail = Assert.Single(tail.TailEvents);
        Assert.Equal(3, onlyTail.Seq);
    }

    [Fact]
    public async Task AtomicLeaseClaimAndWake_HydratesSingleRoomFromPersistedEventStream()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        Guid hostId = Guid.NewGuid();
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "INSERT INTO users (user_id, logto_subject, email, display_name) VALUES (@UserId, @Sub, @Email, 'Lease Host');",
                new { UserId = hostId, Sub = $"lease-{hostId:N}", Email = $"lease-{hostId:N}@musically.test" });
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle pgStores = new(fixture.DataSource);
        string playerSid = Guid.NewGuid().ToString("D");
        string roomCode;

        using (EngineTestHarness origin = pgStores.CreateHarness(new FakeHubContext(), time, "lease-origin"))
        {
            CreateRoomResultDto room = await pgStores.RoomCreation.CreateRoomAsync(
                hostId,
                "Lease Host",
                totalRounds: 1,
                ownerInstanceId: "lease-origin",
                cancellationToken: CancellationToken.None);
            roomCode = room.RoomCode;

            await origin.Grains.GetGrain<IRoomGrain>(room.RoomCode).InitializeCreatedRoomAsync(
                new InitializeCreatedRoomRequest(
                    room.RoomCode,
                    hostId,
                    "Lease Host",
                    SecurityGuards.HashHostToken(room.HostToken),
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
                    room.DisplayToken!,
                    SecurityGuards.HashHostToken(room.DisplayToken!),
                    "local",
                    null,
                    null,
                    [],
                    null,
                    time.GetUtcNow(),
                    "conn-host"));

            await origin.Membership.JoinRoomAsPlayerAsync(room.RoomCode, playerSid, null, "Lease Player", "conn-p1");
            await origin.DrainEventSinkAsync();
        }

        // Creation, host join, and player join must have been persisted to room_events for event-stream hydration.
        IReadOnlyList<PersistedRoomEventRecord> persistedEvents =
            await pgStores.RoomEvents.LoadAllEventsAsync(roomCode);
        Assert.Contains(persistedEvents, e => e.EventType == nameof(RoomCreatedEvent));
        Assert.Contains(persistedEvents, e => e.EventType == nameof(HostJoinedEvent));
        Assert.Contains(persistedEvents, e => e.EventType == nameof(PlayerJoinedEvent));

        // The new room starts in Lobby, which the active-room lease excludes; mark it as an abandoned active room.
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            int aged = await conn.ExecuteAsync(
                "UPDATE rooms SET status = 'Playing', heartbeat_utc = now() - interval '15 seconds' WHERE room_code = @RoomCode AND status = 'Lobby';",
                new { RoomCode = roomCode });
            Assert.Equal(1, aged);
        }

        IReadOnlyList<string>[] claims = await Task.WhenAll(
            pgStores.RoomRecovery.ClaimAbandonedActiveRoomsAsync("lease-node-a", TimeSpan.FromSeconds(5), false, CancellationToken.None),
            pgStores.RoomRecovery.ClaimAbandonedActiveRoomsAsync("lease-node-b", TimeSpan.FromSeconds(5), false, CancellationToken.None));

        IReadOnlyList<string> combinedClaims = [.. claims[0], .. claims[1]];
        Assert.Equal(1, combinedClaims.Count(code => string.Equals(code, roomCode, StringComparison.Ordinal)));
        Assert.Empty(claims[0].Intersect(claims[1], StringComparer.Ordinal));
        string winner = claims[0].Contains(roomCode, StringComparer.Ordinal) ? "lease-node-a" : "lease-node-b";
        string loser = winner == "lease-node-a" ? "lease-node-b" : "lease-node-a";

        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            string? owner = await conn.ExecuteScalarAsync<string?>(
                "SELECT owner_instance_id FROM rooms WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            Assert.Equal(winner, owner);

            // Keep the lease fresh so the startup-sweep assertions below isolate ownership from staleness.
            await conn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = now() WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
        }

        // A fresh-heartbeat room is still re-claimed only by the replica that owns it on startup.
        IReadOnlyList<string> nonOwnerStartupClaims = await pgStores.RoomRecovery.ClaimAbandonedActiveRoomsAsync(
            loser,
            TimeSpan.FromSeconds(5),
            includeOwnedOnStartup: true,
            CancellationToken.None);
        Assert.DoesNotContain(roomCode, nonOwnerStartupClaims);

        IReadOnlyList<string> winnerStartupClaims = await pgStores.RoomRecovery.ClaimAbandonedActiveRoomsAsync(
            winner,
            TimeSpan.FromSeconds(5),
            includeOwnedOnStartup: true,
            CancellationToken.None);
        Assert.Contains(roomCode, winnerStartupClaims);

        using EngineTestHarness takeover = pgStores.CreateHarness(new FakeHubContext(), time, winner);
        await takeover.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        Assert.True(takeover.TryGetRoomState(roomCode, out RoomRuntimeState? hydrated));
        Assert.Equal(roomCode, hydrated!.RoomCode);
        Assert.Equal(hostId, hydrated.HostUserId);
        Assert.Equal("Lease Host", hydrated.HostName);
        Assert.Equal(1, hydrated.TotalRounds);
        Assert.True(hydrated.PlayersBySessionId.TryGetValue(playerSid, out RoomPlayerState? recoveredPlayer));
        Assert.Equal("Lease Player", recoveredPlayer!.DisplayName);
    }
}
