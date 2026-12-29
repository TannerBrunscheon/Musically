using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Game.Replay;
using Musically.API.Gateways;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class GameTapeReplayBuilderTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Build_EmptyOrMissingInitialRoomCreated_ReturnsNull()
    {
        Assert.Null(GameTapeReplayBuilder.Build([]));

        RoomEventEnvelope nonCreated = new(
            Seq: 1,
            RoomCode: "ABCD",
            OccurredAtUtc: new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero),
            SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
            Payload: new DisplayJoinedEvent());

        Assert.Null(GameTapeReplayBuilder.Build([nonCreated]));
    }

    [Fact]
    public async Task Build_LiveStreamVsStrippedPersistedStream_MatchesByteForByteAndRedactsSecrets()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        SelectedTrack[] catalog = CreateCatalogTracks(4);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalog);
        MusicProviderRegistry providerRegistry = new([new LocalDemoMusicProvider(stores.TrackCatalog)]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-replay-unit",
            providerRegistry);

        Guid hostUserId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostUserId,
            "Tape Host",
            totalRounds: 1,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: 5000,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Relative,
            endSongEarlyEnabled: true,
            scoreboardRevealIntervalMs: 0);

        string aliceSid = "11111111-1111-4111-8111-111111111111";
        string bobSid = "22222222-2222-4222-8222-222222222222";
        PlayerJoinResult aliceJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "Alice", "conn-a");
        PlayerJoinResult bobJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, Guid.NewGuid(), "Bob", "conn-b");

        // Song 1 with pause, resume, forward + backward drift, solve, score adjustment, kick
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostUserId, created.HostToken);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? liveState));
        Guid round1Id = liveState!.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostUserId, created.HostToken, round1Id);

        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Playback.PausePlaybackAsync(created.RoomCode, hostUserId, created.HostToken, round1Id);
        time.Advance(TimeSpan.FromSeconds(3));
        await harness.Playback.ResumePlaybackAsync(created.RoomCode, hostUserId, created.HostToken, round1Id, audioCurrentTimeMs: 5_000);

        // Forward drift spike (+4s -> 9s) then backward drift (-2s -> 9s when wall would be 11s)
        time.Advance(TimeSpan.FromSeconds(1));
        await harness.Playback.SyncPlaybackTimeAsync(created.RoomCode, hostUserId, created.HostToken, round1Id, audioCurrentTimeMs: 10_000);
        time.Advance(TimeSpan.FromSeconds(3));
        await harness.Playback.SyncPlaybackTimeAsync(created.RoomCode, hostUserId, created.HostToken, round1Id, audioCurrentTimeMs: 8_000);

        // Live tick emits CharRevealedEvent into live EventStream
        await harness.ProcessTickAsync();
        time.Advance(TimeSpan.FromSeconds(2));
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, round1Id, liveState.CurrentRound.CleanTitle, connectionId: "conn-a");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, round1Id, liveState.CurrentRound.ArtistName, connectionId: "conn-a");

        await harness.RoomModeration.AdjustPlayerScoreAsync(
            created.RoomCode,
            hostUserId,
            created.HostToken,
            bobJoin.CallerPublicPlayerId,
            gameRoundNumber: 1,
            deltaPoints: 150,
            reason: "Bonus");

        // End song 1 -> finish game via Song 2
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostUserId, created.HostToken, round1Id);
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostUserId, created.HostToken);
        Guid round2Id = liveState.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostUserId, created.HostToken, round2Id);
        time.Advance(TimeSpan.FromSeconds(10));
        await harness.RoomModeration.KickPlayerAsync(
            created.RoomCode,
            hostUserId,
            created.HostToken,
            bobJoin.CallerPublicPlayerId,
            reason: "AFK");
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostUserId, created.HostToken, round2Id);
        Assert.Equal(RoomStatus.RoundSummary, liveState.Status);
        await harness.Grains.GetGrain<IRoomGrain>(created.RoomCode).FinishGameAsync(hostUserId, created.HostToken, allowAutoAdvance: false);

        Assert.Equal(RoomStatus.Finished, liveState.Status);

        RoomEventEnvelope[] liveEnvelopes = [.. liveState.EventStream.Envelopes];
        RoomEventEnvelope[] strippedEnvelopes = liveEnvelopes
            .Where(e => e.Payload.Value is not CharRevealedEvent)
            .ToArray();

        GameTapeReplayDto? fromLive = GameTapeReplayBuilder.Build(liveEnvelopes);
        GameTapeReplayDto? fromPersistedShape = GameTapeReplayBuilder.Build(strippedEnvelopes);

        Assert.NotNull(fromLive);
        Assert.NotNull(fromPersistedShape);

        string liveJson = JsonSerializer.Serialize(fromLive);
        string persistedJson = JsonSerializer.Serialize(fromPersistedShape);
        Assert.Equal(persistedJson, liveJson);

        Assert.Equal(RoomStatus.Finished, fromLive!.Status);
        Assert.Equal(ScoringMode.Relative, fromLive.ScoringMode);
        Assert.Equal(2, fromLive.Rounds.Count);
        Assert.Contains(fromLive.Events, e => e.Kind == GameTapeEventKind.CharRevealed);
        Assert.Contains(fromLive.Events, e => e.Kind == GameTapeEventKind.PartSolved && e.PlayerId == aliceJoin.CallerPublicPlayerId);
        Assert.Contains(fromLive.Events, e => e.Kind == GameTapeEventKind.ScoreAdjusted && e.PointsAwarded == 150);
        Assert.Contains(fromLive.Events, e => e.Kind == GameTapeEventKind.PlayerKicked && e.PlayerId == bobJoin.CallerPublicPlayerId);

        // Reveal steps are non-duplicating even with backward drift, and timeline offsets are non-decreasing
        foreach (IGrouping<Guid?, GameTapeEventDto> roundReveals in fromLive.Events
            .Where(e => e.Kind == GameTapeEventKind.CharRevealed)
            .GroupBy(e => e.RoundId))
        {
            HashSet<(RevealTarget Target, int Index)> uniqueKeys = [];
            foreach (GameTapeEventDto evt in roundReveals)
            {
                Assert.NotNull(evt.Reveal);
                Assert.True(uniqueKeys.Add((evt.Reveal!.Target, evt.Reveal.Index)));
            }
        }

        for (int i = 1; i < fromLive.Events.Count; i++)
        {
            Assert.True(fromLive.Events[i].ReplayOffsetMs >= fromLive.Events[i - 1].ReplayOffsetMs);
            Assert.True(fromLive.Events[i].OccurredAtUtc >= fromLive.Events[i - 1].OccurredAtUtc);
        }

        // Strict privacy assertions
        Assert.DoesNotContain(aliceSid, liveJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(bobSid, liveJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(created.HostToken, liveJson, StringComparison.Ordinal);
        Assert.DoesNotContain("/media/secret-uri-", liveJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(hostUserId.ToString("D"), liveJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RoomReplayService_CrashRecoveredTailPlusPersistedPrefix_BuildsCompleteReplay()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero));
        SelectedTrack[] catalog = CreateCatalogTracks(2);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalog);
        using RoomEventPersistenceHostedService sink = new(stores.RoomEvents, stores.Projector);

        Guid hostId = Guid.NewGuid();
        string roomCode;
        string hostToken;
        string playerSid = Guid.NewGuid().ToString("D");

        using (EngineTestHarness origin = stores.CreateHarness(
            new FakeHubContext(),
            time,
            "node-origin",
            roomEventStore: stores.RoomEvents,
            roomEventSink: sink))
        {
            CreateRoomResultDto created = await origin.Lifecycle.CreateRoomAsync(hostId, "OriginHost", 1, "conn-host");
            roomCode = created.RoomCode;
            hostToken = created.HostToken;
            await origin.Membership.JoinRoomAsPlayerAsync(roomCode, playerSid, null, "RecoverPlayer", "conn-p1");
            await origin.StartNextRoundWithStageAsync(roomCode, hostId, created.HostToken);
            Assert.True(origin.TryGetRoomState(roomCode, out RoomRuntimeState? state));
            Guid roundId = state!.CurrentRound!.RoundId;
            await origin.Playback.ConfirmPlaybackStartedAsync(roomCode, hostId, created.HostToken, roundId);
            time.Advance(TimeSpan.FromSeconds(10));
            await origin.Guessing.SubmitGuessAsync(roomCode, playerSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-p1");
        }

        // Drain after disposing origin so its 250ms tick timer cannot enqueue a stale
        // heartbeat-timeout PlaybackPausedEvent after takeover hydrates from the store.
        await sink.DrainAsync();

        // Simulate crash recovery into a fresh grain silo where EventStream holds only post-snapshot tail seq > 1
        using EngineTestHarness takeover = stores.CreateHarness(
            new FakeHubContext(),
            time,
            "node-takeover",
            roomEventStore: stores.RoomEvents,
            roomEventSink: sink);
        await takeover.Grains.GetGrain<IRoomGrain>(roomCode).GetUpcomingQueueAsync(hostId, hostToken);

        Assert.True(takeover.TryGetRoomState(roomCode, out RoomRuntimeState? recovered));
        Assert.NotNull(recovered!.CurrentRound);
        await takeover.Playback.SkipCurrentSongAsync(roomCode, hostId, hostToken, recovered.CurrentRound!.RoundId);
        Assert.Equal(RoomStatus.RoundSummary, recovered.Status);
        await takeover.Grains.GetGrain<IRoomGrain>(roomCode).FinishGameAsync(hostId, hostToken, allowAutoAdvance: false);
        await sink.DrainAsync();

        RoomReplayLookupOutcome outcome = await takeover.Replay.GetReplayAsync(roomCode);

        GameTapeReplayDto replay = Assert.IsType<GameTapeReplayDto>(outcome.Value);
        Assert.Equal(roomCode, replay.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);
        Assert.Single(replay.Rounds);
        Assert.Contains(replay.Events, e => e.Kind == GameTapeEventKind.PartSolved);
        Assert.Contains(replay.Events, e => e.Kind == GameTapeEventKind.RoundCompleted && e.NextStatus == RoomStatus.RoundSummary);
    }

    [Fact]
    public async Task RoomReplayService_LegacyFinishedRoomWithoutEvents_ReturnsReplayDataUnavailable()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        SelectedTrack[] catalog = CreateCatalogTracks(1);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalog);

        // Seed a finished room row without any room_events entries (simulates pre-V11 finished room)
        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(
            Guid.NewGuid(),
            "LegacyHost",
            1,
            "legacy-node",
            "local",
            null,
            [catalog[0].TrackId],
            new CreateRoomHierarchyOptions());
        await stores.RoomLifecycle.FinishRoomAsync(created.RoomCode);

        using EngineTestHarness replayHarness = stores.CreateHarness(
            new FakeHubContext(),
            timeProvider: null,
            "node-legacy");
        RoomReplayLookupOutcome outcome = await replayHarness.Replay.GetReplayAsync(created.RoomCode);

        Assert.IsType<ReplayDataUnavailable>(outcome.Value);
    }

    [Fact]
    public void Build_ForwardDriftJump_FlushesNewlyDueRevealsAtDriftTimestamp()
    {
        DateTimeOffset t0 = new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
        SelectedTrack track = CreateCatalogTracks(1)[0];
        Guid roundId = Guid.NewGuid();

        RoomCreatedEvent created = new(
            Guid.NewGuid(),
            "DriftHost",
            "host-hash",
            1,
            1,
            new RoomOptionsDto(
                new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: 5000,
                ScoreboardRevealIntervalMs: 0),
            null,
            null,
            "local",
            null,
            [track.TrackId],
            []);

        RoomEventEnvelope[] envelopes =
        [
            new(1, "DRFT", t0, 1, created),
            new(2, "DRFT", t0.AddSeconds(1), 1, new RoundStartedEvent(roundId, 1, 1, 1, track, RevealSeed: 42)),
            new(3, "DRFT", t0.AddSeconds(2), 1, new PlaybackStartedEvent(roundId)),
            // At t = 2s + 1s (= 1_000ms played), forward drift +45_000ms jumps clock to 46_000ms
            new(4, "DRFT", t0.AddSeconds(3), 1, new PlaybackDriftAdjustedEvent(roundId, AudioCurrentTimeMs: 46_000, DeltaMs: 45_000)),
            new(5, "DRFT", t0.AddSeconds(5), 1, new RoundCompletedEvent(roundId, 1, 1, RoomStatus.Finished))
        ];

        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(envelopes);
        Assert.NotNull(replay);

        int driftIndex = -1;
        for (int i = 0; i < replay!.Events.Count; i++)
        {
            if (replay.Events[i].Kind == GameTapeEventKind.PlaybackDriftAdjusted)
            {
                driftIndex = i;
                break;
            }
        }

        Assert.True(driftIndex >= 0);
        // Drift jump flushed reveals immediately after drift marker at drift's OccurredAtUtc
        Assert.True(replay.Events.Count > driftIndex + 1);
        Assert.Equal(GameTapeEventKind.CharRevealed, replay.Events[driftIndex + 1].Kind);
        Assert.Equal(t0.AddSeconds(3), replay.Events[driftIndex + 1].OccurredAtUtc);
    }

    private static SelectedTrack[] CreateCatalogTracks(int count)
    {
        SelectedTrack[] tracks = new SelectedTrack[count];
        for (int i = 0; i < count; i++)
        {
            string title = i == 0 ? "Neon Lights" : $"Sample Song {i + 1}";
            string artist = i == 0 ? "Starlight Band" : $"Artist {i + 1}";
            tracks[i] = new SelectedTrack(
                Guid.NewGuid(),
                title,
                title,
                artist,
                $"https://cdn.example/art-{i + 1}.jpg",
                "local",
                $"/media/secret-uri-{i + 1}.mp3",
                0,
                60_000);
        }

        return tracks;
    }
}
