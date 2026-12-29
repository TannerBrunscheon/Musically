using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class GameFlowServiceTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EarlyRoundEndGuard_And_FinishGame_RespectActivePlayersAndStateTransitions()
    {
        if (fixture.DataSource is null) return;
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            // Guard: 0 active players -> advancing to 5s does NOT end round early
            time.Advance(TimeSpan.FromSeconds(5));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Playing, state!.Status);
            Assert.Empty(hub.GetByMethod("StageSummaryUpdated"));

            // Add 2 active players; 1 solves -> still Playing
            string sid1 = Guid.NewGuid().ToString("D");
            string sid2 = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "Alice", "conn-1");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "Bob", "conn-2");

            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid1, roundId, "Midnight Skyline", connectionId: "conn-1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid1, roundId, "Sample Quartet", connectionId: "conn-1");
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Playing, state.Status);

            // 2nd active player disconnects -> remaining active player solved -> tick ends round early!
            await harness.Presence.HandleDisconnectAsync("conn-2");
            await harness.ProcessTickAsync();

            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            RecordedBroadcast ended = Assert.Single(hub.GetByMethod("StageSummaryUpdated"));
            SummaryDetailsDto endedSummary = Assert.IsType<SummaryDetailsDto>(ended.Args[0]);
            Assert.Equal(roundId, endedSummary.RoundId);
            Assert.Equal("Midnight Skyline", endedSummary.SongTitle);
            Assert.Equal("Sample Quartet", endedSummary.SongArtist);
            Assert.Equal("https://cdn.musically.test/art/midnight.jpg", endedSummary.AlbumArtUrl);

            // FinishGame transitions RoundSummary -> Finished, emits GameEnded, and rejects duplicate FinishGame calls
            await harness.Flow.FinishGameAsync(room.RoomCode, hostId, room.HostToken);
            Assert.Equal(RoomStatus.Finished, state.Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Flow.FinishGameAsync(room.RoomCode, hostId, room.HostToken));
            RecordedBroadcast gameEnded = Assert.Single(hub.GetByMethod("GameEnded"));
            Assert.Equal(5, gameEnded.Args[0]);
            IReadOnlyList<PlayerSummaryDto> finalBoard = Assert.IsAssignableFrom<IReadOnlyList<PlayerSummaryDto>>(gameEnded.Args[1]);
            Assert.Equal(2, finalBoard.Count);
        }
    }

    [Fact]
    public async Task StartNextRound_CancellationAfterStoreCommit_ClearsIsStartingRoundAndCompletesTransition()
    {
        if (fixture.DataSource is null) return;
        using CancellationTokenSource cts = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Cancel Track", "Cancel Track", "Cancel Artist", null, "local", "/media/cancel", 0, 60000)
        ]);
        CancelAfterStartRoundStore cancelStore = new(stores.RoundStore, cts);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-cancel",
            roundStoreOverride: cancelStore);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");

        await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken, cts.Token);

        Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
        Assert.False(state!.IsStartingRound);
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.NotNull(state.CurrentRound);
        Assert.Single(hub.GetByMethod("LoadTrack"));
    }

    [Fact]
    public async Task RoundsAndSongsHierarchy_PlaysMultipleSongsPerRound_TransitionsSongRoundAndFinished_AndEmitsDualScoreboards()
    {
        SelectedTrack[] catalogTracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song One", "Song One", "Artist One", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Two", "Song Two", "Artist Two", null, "local", "/media/2", 0, 30000),
            new(Guid.Parse("33333333-3333-4333-8333-333333333333"), "Song Three", "Song Three", "Artist Three", null, "local", "/media/3", 0, 30000),
            new(Guid.Parse("44444444-4444-4444-8444-444444444444"), "Song Four", "Song Four", "Artist Four", null, "local", "/media/4", 0, 30000),
        ];

        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!, catalogTracks);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 2,
                connectionId: "conn-host",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);

            string aliceSid = Guid.NewGuid().ToString("D");
            string bobSid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "Alice", "conn-alice");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, bobSid, null, "Bob", "conn-bob");

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Dictionary<Guid, SelectedTrack> tracksById = catalogTracks.ToDictionary(t => t.TrackId);
            List<RoomStatus> observedStatuses = [];

            for (int step = 1; step <= 4; step++)
            {
                if (step % 2 == 1)
                {
                    await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
                }
                else
                {
                    await harness.Flow.StartNextSongAsync(room.RoomCode, hostId, room.HostToken);
                }

                Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
                await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
                SongContextDto context = Assert.IsType<SongContextDto>(hub.GetByMethod("SongContextUpdated")[^1].Args[0]);
                Assert.Equal(step <= 2 ? 1 : 2, context.GameRoundNumber);
                Assert.Equal(2, context.TotalGameRounds);
                Assert.Equal(step % 2 == 1 ? 1 : 2, context.SongNumber);
                Assert.Equal(2, context.EffectiveSongsInRound);

                SelectedTrack activeTrack = tracksById[state!.CurrentRound!.TrackId];
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, activeTrack.CleanTitle, connectionId: "conn-alice");
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, activeTrack.ArtistName, connectionId: "conn-alice");
                time.Advance(TimeSpan.FromSeconds(5));
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, roundId, activeTrack.CleanTitle, connectionId: "conn-bob");
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, roundId, activeTrack.ArtistName, connectionId: "conn-bob");
                await harness.ProcessTickAsync();

                observedStatuses.Add(state.Status);
                SummaryDetailsDto summary = Assert.IsType<SummaryDetailsDto>(hub.GetByMethod("StageSummaryUpdated")[^1].Args[0]);
                Assert.True(EngineTestUtilities.MeasureJsonBytes(summary) < 4096);
                Assert.Equal(2, summary.PrimaryTop.Count);
                Assert.Equal(2, summary.SecondaryTop.Count);

                if (step is 1 or 3)
                {
                    Assert.Equal(RoomStatus.SongSummary, state.Status);
                    Assert.Equal(SummaryKind.Song, summary.SummaryKind);
                }
                else if (step == 2)
                {
                    Assert.Equal(RoomStatus.RoundSummary, state.Status);
                    Assert.Equal(SummaryKind.Round, summary.SummaryKind);
                }
                else
                {
                    Assert.Equal(RoomStatus.RoundSummary, state.Status);
                    Assert.Equal(SummaryKind.Round, summary.SummaryKind);
                }
            }

            Assert.Equal([RoomStatus.SongSummary, RoomStatus.RoundSummary, RoomStatus.SongSummary, RoomStatus.RoundSummary], observedStatuses);
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).FinishGameAsync(hostId, room.HostToken, allowAutoAdvance: false);
            Assert.Equal(RoomStatus.Finished, state!.Status);
            Assert.Single(hub.GetByMethod("GameEnded"));
            Assert.True(state.PlayersBySessionId[aliceSid].TotalScore > state.PlayersBySessionId[bobSid].TotalScore);
        }
    }

    [Fact]
    public async Task RelativeScoringMode_NormalizesEachCompletedRoundToOneThousandGamePoints_IncludingTies()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Track Alpha", "Track Alpha", "Band Alpha", null, "local", "/media/a", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Track Beta", "Track Beta", "Band Beta", null, "local", "/media/b", 0, 30000),
        ];

        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!, tracks);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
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
                scoringMode: ScoringMode.Relative);

            string aliceSid = Guid.NewGuid().ToString("D");
            string bobSid = Guid.NewGuid().ToString("D");
            string carolSid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "Alice", "conn-a");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, bobSid, null, "Bob", "conn-b");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, carolSid, null, "Carol", "conn-c");

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Dictionary<Guid, SelectedTrack> byId = tracks.ToDictionary(t => t.TrackId);

            // Round 1: Alice solves at 0s (1000 round pts -> 1000 game pts), Bob at ~17.6s (500 round pts -> 500 game pts), Carol misses (0 pts)
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
            SelectedTrack t1 = byId[state!.CurrentRound!.TrackId];
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, r1, t1.CleanTitle, connectionId: "conn-a");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, aliceSid, r1, t1.ArtistName, connectionId: "conn-a");
            time.Advance(TimeSpan.FromMilliseconds(17647));
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, r1, t1.CleanTitle, connectionId: "conn-b");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, r1, t1.ArtistName, connectionId: "conn-b");
            for (int s = 5; s <= 15; s += 5)
            {
                time.Advance(TimeSpan.FromSeconds(5));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r1, 17647 + s * 1000);
            }
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            Assert.Equal(1000, state.PlayersBySessionId[aliceSid].TotalScore);
            int bobAfterR1 = state.PlayersBySessionId[bobSid].TotalScore;
            int expectedBobR1Game = ScoreCalculator.CalculateRelativeGameScore(state.PlayersBySessionId[bobSid].RoundScoresByRound[1], 1000);
            Assert.Equal(expectedBobR1Game, bobAfterR1);
            Assert.Equal(0, state.PlayersBySessionId[carolSid].TotalScore);

            // Round 2: Bob and Carol tie for 1st at 0s -> BOTH earn 1000 game pts!
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid r2 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r2);
            SelectedTrack t2 = byId[state.CurrentRound!.TrackId];
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, r2, t2.CleanTitle, connectionId: "conn-b");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, bobSid, r2, t2.ArtistName, connectionId: "conn-b");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, carolSid, r2, t2.CleanTitle, connectionId: "conn-c");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, carolSid, r2, t2.ArtistName, connectionId: "conn-c");
            for (int s = 5; s <= 30; s += 5)
            {
                time.Advance(TimeSpan.FromSeconds(5));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r2, s * 1000);
            }
            await harness.ProcessTickAsync();

            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).FinishGameAsync(hostId, room.HostToken, allowAutoAdvance: false);
            Assert.Equal(RoomStatus.Finished, state.Status);
            Assert.Equal(1000, state.PlayersBySessionId[aliceSid].TotalScore);
            Assert.Equal(expectedBobR1Game + 1000, state.PlayersBySessionId[bobSid].TotalScore);
            Assert.Equal(1000, state.PlayersBySessionId[carolSid].TotalScore);
        }
    }

    [Fact]
    public void GameFlowDecisions_PrepareAndTransition_FollowsSongRoundFinishedAndStageRevealRules()
    {
        DateTimeOffset now = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        Guid queuedTrack1 = Guid.NewGuid();
        RoomRuntimeState state = new("FLW1", hostId, "Host", SecurityGuards.HashHostToken("host-tok"), 2)
        {
            DisplayTokenHash = SecurityGuards.HashHostToken("disp-tok")
        };
        state.RoundPlans.Add(new RoomRoundPlanState
        {
            GameRoundNumber = 1,
            ProviderType = "spotify",
            ExternalPlaylistId = "pl-1",
            PlaylistName = "Mix 1",
            ConfiguredSongsCount = 2,
            EffectiveSongsCount = 2,
            QueuedTrackIds = [queuedTrack1]
        });
        state.RoundPlans.Add(new RoomRoundPlanState
        {
            GameRoundNumber = 2,
            ProviderType = "local",
            ConfiguredSongsCount = 1,
            EffectiveSongsCount = 1
        });

        // Round 1 requires at least one connected Stage Display
        Assert.Throws<InvalidOperationException>(() =>
            GameFlowDecisions.PrepareStartNextRound(state, hostId, "host-tok", allowAutoAdvance: false));

        state.DisplayConnectionIds.Add("disp-conn-1");
        StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(state, hostId, "host-tok", allowAutoAdvance: false);
        Assert.Equal((1, 1, 1), (prep.NextRoundNumber, prep.NextGameRoundNumber, prep.NextSongNumber));
        Assert.Equal("spotify", prep.ProviderType);
        Assert.Equal(queuedTrack1, prep.PreferredTrackId);
        Assert.True(state.IsStartingRound);

        state.IsStartingRound = false;
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(1));
        RoomRoundConfig round1Song1 = new(Guid.NewGuid(), 1, queuedTrack1, "spotify", "/m/1", "Title", "Title", "Artist", null, 0, 30000, 1, schedule.InitialTitleMask, schedule.InitialArtistMask, schedule, 1, 1);
        state.BeginBufferingRound(round1Song1);
        state.StartPlaying(now);

        // QR overlay rejected during Playing
        Assert.Throws<InvalidOperationException>(() =>
            GameFlowDecisions.DecideSetStageJoinQrOverlay(state, hostId, "host-tok", showJoinQrOverlay: true, now.AddSeconds(5)));

        EndRoundTickAction songSummary = GameFlowDecisions.TransitionToRoundSummary(state, round1Song1, now.AddSeconds(10));
        Assert.False(songSummary.IsGameFinished);
        Assert.Equal(RoomStatus.SongSummary, state.Status);
        Assert.True(GameFlowDecisions.DecideSetStageJoinQrOverlay(state, hostId, "host-tok", showJoinQrOverlay: true, now.AddSeconds(11)));
        Assert.True(state.ShowJoinQrOverlay);
        Assert.False(GameFlowDecisions.DecideSetStageJoinQrOverlay(state, hostId, "host-tok", showJoinQrOverlay: true, now.AddSeconds(12)));
        Assert.True(GameFlowDecisions.DecideSetStageJoinQrOverlay(state, hostId, "host-tok", showJoinQrOverlay: false, now.AddSeconds(13)));
        Assert.False(state.ShowJoinQrOverlay);
    }
}
