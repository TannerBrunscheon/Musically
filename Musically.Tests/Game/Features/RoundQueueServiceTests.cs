using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Queue;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Game;

[Collection(RoomEngineCollection.Name)]
public sealed class RoundQueueServiceTests(RoomEngineDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetTablesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PreMaterializedQueue_WithinRoundEditingSequentialConsumptionAndHostOnlyIsolation()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        SelectedTrack[] catalogTracks = Enumerable.Range(1, 6)
            .Select(i => new SelectedTrack(
                Guid.NewGuid(),
                $"Track Raw {i}",
                $"Track Clean {i}",
                $"Artist {i}",
                null,
                "local",
                $"/media/{i}.mp3",
                0,
                60000))
            .ToArray();

        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalogTracks);
        LocalDemoMusicProvider localProvider = new(stores.TrackCatalog);
        MusicProviderRegistry registry = new([localProvider]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-queue-1",
            registry);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "Queue Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        // 1. Pre-materialized queue has 2 rounds x 2 songs with zero cross-round duplicates
        RoomQueueDto initialQueue = await harness.RoundQueue.GetUpcomingQueueAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(2, initialQueue.Rounds.Count);
        Assert.Equal(2, initialQueue.Rounds[0].Songs.Count);
        Assert.Equal(2, initialQueue.Rounds[1].Songs.Count);
        Guid[] allFourIds = initialQueue.Rounds.SelectMany(r => r.Songs.Select(s => s.TrackId)).ToArray();
        Assert.Equal(4, allFourIds.Distinct().Count());
        Assert.All(initialQueue.Rounds.SelectMany(r => r.Songs), s => Assert.Equal("upcoming", s.Status));

        // 2. Reorder within Round 1 succeeds and rejects cross-round foreign IDs
        Guid r1First = initialQueue.Rounds[0].Songs[0].TrackId;
        Guid r1Second = initialQueue.Rounds[0].Songs[1].TrackId;
        Guid r2First = initialQueue.Rounds[1].Songs[0].TrackId;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.ReorderRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, [r1Second, r2First]));

        RoomQueueDto reordered = await harness.RoundQueue.ReorderRoundQueueAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            [r1Second, r1First]);
        Assert.Equal(r1Second, reordered.Rounds[0].Songs[0].TrackId);
        Assert.Equal(r1First, reordered.Rounds[0].Songs[1].TrackId);

        // 3. Starting Round 1 Song 1 consumes exact queued track #1 (r1Second) and locks slot #1
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(r1Second, state!.CurrentRound!.TrackId);

        RoomQueueDto duringSong1 = await harness.RoundQueue.GetUpcomingQueueAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal("playing", duringSong1.Rounds[0].Songs[0].Status);
        Assert.Equal("upcoming", duringSong1.Rounds[0].Songs[1].Status);

        // Locked slot #1 cannot be replaced; Round 1 playlist cannot be changed once started
        Guid unusedTrackId = catalogTracks.Select(t => t.TrackId).Except(allFourIds).First();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 1, unusedTrackId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.UpdateRoundPlaylistAsync(created.RoomCode, hostId, created.HostToken, 1, "local", null, "Demo"));

        // 4. Search within Round 1 playlist excludes tracks already queued in Round 1 (6 pool - 2 queued = 4 unused)
        Assert.Equal(4, duringSong1.Rounds[0].RemainingPoolTracksCount);
        IReadOnlyList<PlaylistTrackOptionDto> searchMatches = await harness.RoundQueue.SearchRoundPlaylistTracksAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            query: "Track Clean",
            limit: 10);
        Assert.Equal(4, searchMatches.Count);
        Assert.DoesNotContain(searchMatches, m => m.TrackId == r1Second || m.TrackId == r1First);

        // Replacing slot #2 with a track already queued in Round 1 (r1Second) is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2, r1Second));

        RoomQueueDto afterSwap = await harness.RoundQueue.ReplaceQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            2,
            unusedTrackId);
        Assert.Equal(unusedTrackId, afterSwap.Rounds[0].Songs[1].TrackId);
        Assert.Equal(4, afterSwap.Rounds[0].RemainingPoolTracksCount);

        // 5. Add +1 song to active Round 1 (within its playlist) increases effectiveSongsCount to 3 & decrements remaining pool
        Guid sixthTrackId = catalogTracks.Select(t => t.TrackId).Except(allFourIds).Last();
        RoomQueueDto afterAdd = await harness.RoundQueue.AddTrackToRoundQueueAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            sixthTrackId);
        Assert.Equal(3, afterAdd.Rounds[0].EffectiveSongsCount);
        Assert.Equal(3, afterAdd.Rounds[0].RemainingPoolTracksCount);
        Assert.Equal(sixthTrackId, afterAdd.Rounds[0].Songs[2].TrackId);

        // Adding a duplicate track already queued in Round 1 is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.AddTrackToRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, sixthTrackId));

        // Removing locked slot #1 is rejected; removing upcoming slot #3 shortens Round 1 back to 2 songs and frees pool track
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.RemoveQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 1));

        RoomQueueDto afterRemove = await harness.RoundQueue.RemoveQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            3);
        Assert.Equal(2, afterRemove.Rounds[0].EffectiveSongsCount);
        Assert.Equal(4, afterRemove.Rounds[0].RemainingPoolTracksCount);

        // Removing Round 2 down to 1 song succeeds; trying to remove the final remaining song is rejected
        RoomQueueDto afterShortenR2 = await harness.RoundQueue.RemoveQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            2,
            2);
        Assert.Equal(1, afterShortenR2.Rounds[1].EffectiveSongsCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.RemoveQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 2, 1));

        // SetRoundSongCount grows Round 2 from 1 -> 4 (autofilling random non-duplicate songs), then shrinks from bottom to 2
        Guid r2KeptFirst = afterShortenR2.Rounds[1].Songs[0].TrackId;
        RoomQueueDto afterGrowR2 = await harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 4);
        Assert.Equal(4, afterGrowR2.Rounds[1].EffectiveSongsCount);
        Assert.Equal(4, afterGrowR2.Rounds[1].Songs.Select(s => s.TrackId).Distinct().Count());
        Assert.Equal(r2KeptFirst, afterGrowR2.Rounds[1].Songs[0].TrackId);
        Guid r2KeptSecond = afterGrowR2.Rounds[1].Songs[1].TrackId;

        RoomQueueDto afterTrimR2 = await harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 2);
        Assert.Equal(2, afterTrimR2.Rounds[1].EffectiveSongsCount);
        Assert.Equal(r2KeptFirst, afterTrimR2.Rounds[1].Songs[0].TrackId);
        Assert.Equal(r2KeptSecond, afterTrimR2.Rounds[1].Songs[1].TrackId);

        // Exceeding playlist pool size (6) or shrinking below 1 is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 7));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 0));

        // ShuffleRoundQueue regenerates unlocked upcoming slots in Round 1 while keeping locked slot #1 untouched
        Guid lockedSlot1BeforeShuffle = afterRemove.Rounds[0].Songs[0].TrackId;
        Guid upcomingSlot2BeforeShuffle = afterRemove.Rounds[0].Songs[1].TrackId;
        RoomQueueDto afterShuffleR1 = await harness.RoundQueue.ShuffleRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1);
        Assert.Equal(lockedSlot1BeforeShuffle, afterShuffleR1.Rounds[0].Songs[0].TrackId);
        Assert.NotEqual(upcomingSlot2BeforeShuffle, afterShuffleR1.Rounds[0].Songs[1].TrackId);
        Assert.Equal(2, afterShuffleR1.Rounds[0].Songs.Select(s => s.TrackId).Distinct().Count());

        // Restore upcoming slot #2 to unusedTrackId for step 6 sequential playback verification
        await harness.RoundQueue.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2, unusedTrackId);

        // Shrink Round 2 back to 1 song for step 7 playlist switch assertion
        await harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 1);

        // Foreign track not in playlist is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.RoundQueue.AddTrackToRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, Guid.NewGuid()));

        // 6. Skip Song 1 -> StartNextSong plays the exact swapped Song 2 (unusedTrackId)
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, state.CurrentRound.RoundId);
        await harness.Flow.StartNextSongAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(unusedTrackId, state.CurrentRound.TrackId);

        // 7. Unstarted Round 2 playlist switch succeeds (preserves shortened 1-song configured count)
        RoomQueueDto afterPlaylistSwitch = await harness.RoundQueue.UpdateRoundPlaylistAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            2,
            "local",
            null,
            "Fresh Demo Mix");
        Assert.Equal("Fresh Demo Mix", afterPlaylistSwitch.Rounds[1].PlaylistName);
        Assert.Single(afterPlaylistSwitch.Rounds[1].Songs);

        // 8. RoomQueueUpdated broadcasts exclusively to :host — NEVER :display or :players
        IReadOnlyList<RecordedBroadcast> queueBroadcasts = hub.GetByMethod("RoomQueueUpdated");
        Assert.NotEmpty(queueBroadcasts);
        string expectedHostGroup = RoomDomainRules.HostGroup(created.RoomCode);
        Assert.All(queueBroadcasts, b =>
        {
            Assert.Equal(expectedHostGroup, b.Target);
            Assert.DoesNotContain(":display", b.Target);
            Assert.DoesNotContain(":players", b.Target);
        });
    }

    [Fact]
    public async Task PreMaterializedQueue_PersistsAndSurvivesPostgresCrashRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection seedConn = await fixture.DataSource.OpenConnectionAsync();
        Guid hostId = Guid.NewGuid();
        await seedConn.ExecuteAsync(
            """
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@HostId, @Sub, @Email, 'PG Queue Host');
            """,
            new { HostId = hostId, Sub = $"pg-q-sub-{hostId:N}", Email = $"pg-q-{hostId:N}@musically.test" });

        List<Guid> seededIds = [];
        for (int i = 1; i <= 5; i++)
        {
            Guid tid = Guid.NewGuid();
            seededIds.Add(tid);
            await seedConn.ExecuteAsync(
                """
                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', @RawTitle, @CleanTitle, @ArtistName, @AudioUrl, 0, 60000, true);
                """,
                new
                {
                    TrackId = tid,
                    RawTitle = $"PG Queue Song {i}",
                    CleanTitle = $"PG Queue Song {i}",
                    ArtistName = $"PG Artist {i}",
                    AudioUrl = $"/media/{tid:D}"
                });
        }

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        PostgresTrackCatalogService trackCatalog = new(fixture.DataSource);
        MusicProviderRegistry registry = new([new LocalDemoMusicProvider(trackCatalog)]);
        FakeHubContext hub1 = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.Zero));

        string roomCode;
        string hostToken;
        Guid expectedRound2First;
        Guid expectedRound2Second;

        using (EngineTestHarness nodeA = pgStores.CreateHarness(
            hub1,
            time,
            "node-A",
            registry))
        {
            CreateRoomResultDto created = await nodeA.Lifecycle.CreateRoomAsync(
                hostId,
                "PG Queue Host",
                totalRounds: 2,
                connectionId: "conn-host-a",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);
            roomCode = created.RoomCode;
            hostToken = created.HostToken;

            // Reverse Round 2's queue and start Round 1 Song 1 so room is active
            RoomQueueDto before = await nodeA.RoundQueue.GetUpcomingQueueAsync(roomCode, hostId, hostToken);
            expectedRound2First = before.Rounds[1].Songs[1].TrackId;
            expectedRound2Second = before.Rounds[1].Songs[0].TrackId;
            await nodeA.RoundQueue.ReorderRoundQueueAsync(roomCode, hostId, hostToken, 2, [expectedRound2First, expectedRound2Second]);

            await nodeA.StartNextRoundWithStageAsync(roomCode, hostId, hostToken);
            await nodeA.DrainEventSinkAsync();
        }

        // Simulate stale heartbeat so nodeB claims the room
        await seedConn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '30 seconds' WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });

        FakeHubContext hub2 = new();
        using EngineTestHarness nodeB = pgStores.CreateHarness(
            hub2,
            time,
            "node-B",
            registry);

        await nodeB.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);

        RoomQueueDto recoveredQueue = await nodeB.RoundQueue.GetUpcomingQueueAsync(roomCode, hostId, hostToken);
        Assert.Equal(2, recoveredQueue.Rounds.Count);
        Assert.Equal("playing", recoveredQueue.Rounds[0].Songs[0].Status);
        Assert.Equal(expectedRound2First, recoveredQueue.Rounds[1].Songs[0].TrackId);
        Assert.Equal(expectedRound2Second, recoveredQueue.Rounds[1].Songs[1].TrackId);
        Assert.StartsWith("PG Queue Song", recoveredQueue.Rounds[1].Songs[0].CleanTitle);
    }

    [Fact]
    public void GameHub_Slice2QueueMethods_AllEnforceAuthorize()
    {
        Type hubType = typeof(GameHub);
        string[] queueMethods =
        [
            nameof(GameHub.GetUpcomingQueue),
            nameof(GameHub.SearchRoundPlaylistTracks),
            nameof(GameHub.ReorderRoundQueue),
            nameof(GameHub.ReplaceQueuedTrack),
            nameof(GameHub.AddTrackToRoundQueue),
            nameof(GameHub.RemoveQueuedTrack),
            nameof(GameHub.SetRoundSongCount),
            nameof(GameHub.ShuffleRoundQueue),
            nameof(GameHub.UpdateRoundPlaylist)
        ];

        foreach (string methodName in queueMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    [Fact]
    public void QueueOutcomeBuilder_BuildSongContextAndMaybeFinalizeOnShrink_TransitionsToFinishedOnFinalRoundShrink()
    {
        DateTimeOffset now = new(2026, 12, 13, 13, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        Guid trackId = Guid.NewGuid();
        RoomRuntimeState state = new(
            "QUE1", hostId, "Host", SecurityGuards.HashHostToken(SecurityGuards.GenerateHostToken()), totalRounds: 1, songsPerRound: 1)
        {
            CurrentGameRoundNumber = 1,
            CurrentSongNumber = 1
        };
        state.HydrateRecoveredStatus(RoomStatus.SongSummary);

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Test Song", "Test Artist", 30000, new Random(1));
        state.CurrentRound = new RoomRoundConfig(
            Guid.NewGuid(), 1, trackId, "local", "/media/1", "Test Song",
            "Test Song", "Test Artist", null, 0, 30000, 1,
            schedule.InitialTitleMask, schedule.InitialArtistMask, schedule,
            GameRoundNumber: 1, SongNumber: 1);

        RoomRoundPlanState plan = new()
        {
            GameRoundNumber = 1,
            PlaylistName = "Final Mix",
            ConfiguredSongsCount = 1,
            QueuedTrackIds = [trackId]
        };
        state.PlayersBySessionId["p1"] = new RoomPlayerState
        {
            PlayerSessionId = "p1",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "Alice",
            LastSeenUtc = now,
            CurrentRoundScore = 600
        };

        (SongContextDto? songContext, ShrinkFinalizedRoundDispatch? finalized) =
            QueueOutcomeBuilder.BuildSongContextAndMaybeFinalizeOnShrink(state, plan, now);

        Assert.NotNull(songContext);
        Assert.Equal("Final Mix", songContext!.RoundPlaylistName);
        Assert.NotNull(finalized);
        Assert.True(finalized!.GameEnded);
        Assert.Equal(RoomStatus.Finished, state.Status);
        Assert.True(plan.IsCompleted);
        Assert.Equal(600, state.PlayersBySessionId["p1"].TotalScore);
    }

    [Fact]
    public async Task UpdateRoundPlaylistAsync_SlowExternalProviderResolution_DoesNotStallOtherGrainTurnsOnSameRoom()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        SelectedTrack[] catalogTracks = Enumerable.Range(1, 4)
            .Select(i => new SelectedTrack(
                Guid.NewGuid(),
                $"Local Track {i}",
                $"Local Track {i}",
                $"Local Artist {i}",
                null,
                "local",
                $"/media/{i}.mp3",
                0,
                30000))
            .ToArray();

        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalogTracks);
        LocalDemoMusicProvider localProvider = new(stores.TrackCatalog);

        TaskCompletionSource<bool> enteredSlowResolve = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<ResolvePlaylistOutcome> releaseSlowResolve = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SlowPlaylistMusicProvider spotifyStub = new(enteredSlowResolve, releaseSlowResolve);
        MusicProviderRegistry registry = new([localProvider, spotifyStub]);

        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-queue-async",
            registry);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        string playerSid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, playerSid, null, "Tester", "conn-p1");
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        // Start Round 2 playlist switch, which enters external Spotify playlist resolution outside the grain turn.
        Task<RoomQueueDto> playlistTask = harness.RoundQueue.UpdateRoundPlaylistAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            gameRoundNumber: 2,
            providerType: "spotify",
            externalPlaylistId: "spotify:playlist:slow-mix",
            playlistName: "Slow Mix");

        await enteredSlowResolve.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(playlistTask.IsCompleted);

        // While external HTTP is stalled, other turns on the SAME RoomGrain complete immediately!
        RoomQueueDto concurrentQueue = await harness.RoundQueue.GetUpcomingQueueAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(2, concurrentQueue.Rounds.Count);

        time.Advance(TimeSpan.FromSeconds(1));
        await harness.Playback.SyncPlaybackTimeAsync(created.RoomCode, hostId, created.HostToken, roundId, 1000);
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, playerSid, roundId, "Local Track 1", connectionId: "conn-p1");

        // Now complete external playlist resolution and verify Round 2 playlist commit succeeds.
        Guid spotifyTrackId = Guid.NewGuid();
        releaseSlowResolve.SetResult(new PlaylistResolutionSuccess(
        [
            new ResolvedMusicTrack(
                spotifyTrackId,
                "spotify",
                "sp-track-1",
                "Spotify Hit",
                "Spotify Hit",
                "Star Band",
                null,
                null,
                "spotify:track:sp-track-1",
                0,
                30000)
        ]));

        RoomQueueDto updated = await playlistTask;
        RoundQueueGroupDto round2 = Assert.Single(updated.Rounds, r => r.GameRoundNumber == 2);
        Assert.Equal("spotify", round2.ProviderType);
        Assert.Equal("Slow Mix", round2.PlaylistName);
        Assert.Equal(spotifyTrackId, Assert.Single(round2.Songs).TrackId);
    }

    private sealed class SlowPlaylistMusicProvider(
        TaskCompletionSource<bool> enteredResolve,
        TaskCompletionSource<ResolvePlaylistOutcome> gate) : IMusicProvider
    {
        public string ProviderType => "spotify";
        public string DisplayName => "Spotify Stub";
        public bool RequiresUserConnection => false;
        public bool IsConfigured => true;

        public async Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
            Guid hostUserId,
            string? externalPlaylistId,
            CancellationToken cancellationToken = default)
        {
            enteredResolve.TrySetResult(true);
            return await gate.Task.WaitAsync(cancellationToken);
        }

        public Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
            SelectedTrack track,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ResolvePlaybackOutcome>(new PlaybackResolutionSuccess(
                new ResolvedPlayback(track.ProviderType, track.PlaybackUri, track.StartOffsetMs, track.DurationMs)));
    }
}
