using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.API.Persistence.Shared;
using Musically.Tests.Infrastructure;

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
                ScoringMode.Absolute,
                EndSongEarlyEnabled: true,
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
        (EngineTestHarness harness, FakeHubContext _, StrictHotPathStoreSet store, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness();

        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 1, "conn-host");
            string playerSid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, playerSid, null, "Player1", "conn-p1");

            await harness.Flow.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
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
        InMemoryStoreBundle stores = new([track]);
        using Musically.API.Persistence.Projectors.RoomEventPersistenceHostedService eventSink = new(stores.RoomEvents, stores.Projector);

        string roomCode;
        Guid hostId = Guid.NewGuid();
        string playerSid = Guid.NewGuid().ToString("D");

        using (EngineTestHarness origin = stores.CreateHarness(
            new FakeHubContext(),
            time,
            "node-origin",
            eventStoreOverride: stores.RoomEvents,
            roomEventSink: eventSink))
        {
            CreateRoomResultDto created = await origin.Lifecycle.CreateRoomAsync(hostId, "OriginHost", 1, "conn-host");
            roomCode = created.RoomCode;
            await origin.Membership.JoinRoomAsPlayerAsync(roomCode, playerSid, null, "Reborn", "conn-p1");
            await origin.Flow.StartNextRoundAsync(roomCode, hostId, created.HostToken);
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
        Assert.True(stores.Database.Rooms.TryGetValue(roomCode, out InMemoryRoomEntry? dbEntry));
        dbEntry!.HeartbeatUtc = time.GetUtcNow().AddSeconds(-15);

        FakeHubContext takeoverHub = new();
        InterceptingRecoveryStore claimStub = new(
            stores.RoomRecovery,
            (owner, _, _, _) => Task.FromResult<IReadOnlyList<RecoveredRoomRecord>>(
            [
                new RecoveredRoomRecord(
                    roomCode,
                    hostId,
                    "OriginHost",
                    "host-hash",
                    RoomStatus.Playing,
                    1,
                    1,
                    owner,
                    dbEntry!.HeartbeatUtc,
                    CurrentRound: null,
                    Players: [],
                    CurrentRoundSolves: [])
            ]));

        using EngineTestHarness takeover = stores.CreateHarness(
            takeoverHub,
            time,
            "node-takeover",
            recoveryStoreOverride: claimStub);

        // Advance clock 5s during crash outage -> catch-up reveals should be applied and broadcast
        time.Advance(TimeSpan.FromSeconds(5));
        await takeover.Recovery.ProcessHeartbeatAndRecoveryAsync();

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
                ScoringMode.Absolute,
                EndSongEarlyEnabled: true,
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

        await eventStore.UpsertSnapshotAsync(new PersistedRoomSnapshotRecord(roomCode, 2, 1, snap2Json, t0.AddSeconds(1)));
        await eventStore.UpsertSnapshotAsync(new PersistedRoomSnapshotRecord(roomCode, 1, 1, staleSnap1Json, t0));

        RoomEventTailResult tail = await eventStore.LoadSnapshotAndTailAsync(roomCode);
        Assert.NotNull(tail.Snapshot);
        Assert.Equal(2, tail.Snapshot!.Seq);
        PersistedRoomEventRecord onlyTail = Assert.Single(tail.TailEvents);
        Assert.Equal(3, onlyTail.Seq);
    }
}
