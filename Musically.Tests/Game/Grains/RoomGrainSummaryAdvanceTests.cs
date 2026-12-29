using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Game.Tick;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomGrainSummaryAdvanceTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    [Fact]
    public async Task AutoAdvance_DisabledByDefault_NeverLeavesRoundSummaryAutomatically()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
            await harness.ProcessTickAsync();

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Assert.False(state!.AutoAdvanceEnabled);
            Assert.Equal(RoomStatus.RoundSummary, state.Status);

            time.Advance(TimeSpan.FromSeconds(60));
            await harness.ProcessTickAsync();

            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            Assert.Single(hub.GetByMethod("LoadTrack"));
            Assert.Empty(hub.GetByMethod("GameEnded"));
        }
    }

    [Fact]
    public async Task AutoAdvance_Enabled_ClampsDuration_AdvancesRounds_AndFinishesGameOnFinalRound()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 5,
                connectionId: "conn-host",
                autoAdvance: true,
                summaryDurationMs: 1000); // clamped to MinSummaryDurationMs (3000ms)

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Assert.True(state!.AutoAdvanceEnabled);
            Assert.Equal(RoomRuntimeState.MinSummaryDurationMs, state.SummaryDurationMs);

            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

            // Round 1 -> RoundSummary
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid round1 = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round1);
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round1, "Midnight Skyline", connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round1, "Sample Quartet", connectionId: "conn-p1");
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.RoundSummary, state.Status);

            // Before 3000ms -> stays in RoundSummary
            time.Advance(TimeSpan.FromMilliseconds(2500));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.RoundSummary, state.Status);

            // At 3000ms -> auto-advances to Round 2 (Buffering + LoadTrack)
            time.Advance(TimeSpan.FromMilliseconds(500));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentRoundNumber);
            Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

            // Toggle auto-advance OFF -> Round 2 RoundSummary does NOT auto-advance
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: false, SummaryDurationMs: 5000));
            Guid round2 = (Guid)hub.GetByMethod("LoadTrack")[1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round2);
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round2, "Midnight Skyline", connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round2, "Sample Quartet", connectionId: "conn-p1");
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.RoundSummary, state.Status);

            time.Advance(TimeSpan.FromSeconds(15));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

            // Re-enable auto-advance with over-max duration (50000ms -> clamped to 30000ms) and play through Round 5
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 50000));
            Assert.Equal(RoomRuntimeState.MaxSummaryDurationMs, state.SummaryDurationMs);

            // Toggling enabled=true while already in RoundSummary triggers after 30000ms -> Round 3
            time.Advance(TimeSpan.FromMilliseconds(30000));
            await harness.ProcessTickAsync();
            Assert.Equal(3, state.CurrentRoundNumber);

            for (int r = 3; r <= 5; r++)
            {
                Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
                await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
                await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
                await harness.ProcessTickAsync();

                if (r < 5)
                {
                    Assert.Equal(RoomStatus.RoundSummary, state.Status);
                    time.Advance(TimeSpan.FromMilliseconds(30000));
                    await harness.ProcessTickAsync();
                    Assert.Equal(RoomStatus.Buffering, state.Status);
                    Assert.Equal(r + 1, state.CurrentRoundNumber);
                }
                else
                {
                    Assert.Equal(RoomStatus.RoundSummary, state.Status);
                    time.Advance(TimeSpan.FromMilliseconds(30000));
                    await harness.ProcessTickAsync();
                    Assert.Equal(RoomStatus.Finished, state.Status);
                }
            }

            RecordedBroadcast gameEnded = Assert.Single(hub.GetByMethod("GameEnded"));
            Assert.Equal(5, gameEnded.Args[0]);
        }
    }

    [Fact]
    public async Task AutoAdvance_ManualStartNextRound_CancelsPendingAutoAdvanceWithoutDoubleStart()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 5,
                connectionId: "conn-host",
                autoAdvance: true,
                summaryDurationMs: 5000);

            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid round1 = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round1);
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round1, "Midnight Skyline", connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, round1, "Sample Quartet", connectionId: "conn-p1");
            await harness.ProcessTickAsync();

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Assert.Equal(RoomStatus.RoundSummary, state!.Status);

            // Host manually advances at 4000ms (before 5000ms auto-advance fires)
            time.Advance(TimeSpan.FromMilliseconds(4000));
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentRoundNumber);
            Assert.Null(state.RoundSummaryEnteredAtUtc);
            Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

            // Advance past original 5000ms mark -> tick does NOT double-start Round 3
            time.Advance(TimeSpan.FromMilliseconds(5000));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentRoundNumber);
            Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);
        }
    }

    [Fact]
    public async Task AutoAdvance_HoldsDuringBottomUpReveal_UntilHoldExpiresOrHostCompletesReveal_AndReturnsUncappedScoreboards()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!, tracks);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 1,
                connectionId: "conn-host",
                autoAdvance: true,
                summaryDurationMs: RoomRuntimeState.MinSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);

            for (int i = 1; i <= 23; i++)
            {
                await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
            }

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            // Let the round timer expire to enter SongSummary (keeping host audio heartbeat alive every 5s)
            for (int s = 5; s <= 30; s += 5)
            {
                time.Advance(TimeSpan.FromSeconds(5));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r1, s * 1000);
            }
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.SongSummary, state!.Status);

            // Broadcast stays capped at 10 per board (< 4 KB PostgreSignalR budget) while GetRoomScoreboardsAsync returns all 23!
            SummaryDetailsDto summary = Assert.IsType<SummaryDetailsDto>(hub.GetByMethod("StageSummaryUpdated")[^1].Args[0]);
            Assert.Equal(23, summary.TotalPlayerCount);
            Assert.Equal(RoomDomainRules.MaxSummaryPreviewEntries, summary.PrimaryTop.Count);
            Assert.Equal(RoomDomainRules.MaxSummaryPreviewEntries, summary.SecondaryTop.Count);
            Assert.True(EngineTestUtilities.MeasureJsonBytes(summary) < 4096);

            RoomScoreboardsDto fullBoards = await harness.Flow.GetRoomScoreboardsAsync(room.RoomCode);
            Assert.Equal(23, fullBoards.PrimaryLeaderboard.Count);
            Assert.Equal(23, fullBoards.SecondaryLeaderboard.Count);

            // With 23 players, reveal hold = (4 + 5) * 1.5s = 13.5s -> 10s > 3s summaryDurationMs must STILL hold!
            time.Advance(TimeSpan.FromSeconds(10));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.SongSummary, state.Status);

            // Host clicks Reveal All -> broadcasts ScoreboardRevealCompleted + holds SummaryDurationMs so #1 stays visible before advancing!
            await harness.Flow.CompleteScoreboardRevealAsync(room.RoomCode, hostId, room.HostToken);
            Assert.Single(hub.GetByMethod("ScoreboardRevealCompleted"));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.SongSummary, state.Status);

            time.Advance(TimeSpan.FromMilliseconds(RoomRuntimeState.MinSummaryDurationMs));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentSongNumber);
        }
    }

    [Fact]
    public async Task AutoAdvance_WaitsForFullBottomUpRevealPlusSummaryHold_BeforeAdvancing()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!, tracks);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            const int summaryDurationMs = 5000;
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 1,
                connectionId: "conn-host",
                autoAdvance: true,
                summaryDurationMs: summaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);

            for (int i = 1; i <= 12; i++)
            {
                await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
            }

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            // Finish Song 1 -> enters SongSummary
            await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.Equal(RoomStatus.SongSummary, state!.Status);

            // 12 players => 5 reveal steps ([#11-#12], [#4-#10], #3, #2, #1) => 4 * 1500ms = 6000ms reveal lead time + 5000ms hold = 11000ms total.
            Assert.Equal(6000, ScoreCalculator.ComputeScoreboardRevealHoldMs(12));

            // Step through all 4 reveal intervals (1500ms each) to finish the 5-step bottom-up reveal (6000ms total)
            for (int step = 2; step <= 5; step++)
            {
                time.Advance(TimeSpan.FromMilliseconds(1500));
                await harness.ProcessTickAsync();
                Assert.Equal(step, state.RevealedStepIndex);
                Assert.Equal(RoomStatus.SongSummary, state.Status);
            }
            Assert.True(state.ScoreboardRevealCompleted);

            // At 13s (4s of 5s post-reveal hold elapsed): STILL holding
            time.Advance(TimeSpan.FromSeconds(4));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.SongSummary, state.Status);

            // At 14s (full 9s reveal + 5s summary hold elapsed): auto-advances to Song 2
            time.Advance(TimeSpan.FromSeconds(1));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentSongNumber);
        }
    }

    [Fact]
    public async Task AutoAdvance_StartsHoldCountdownOnlyAfterStageReportsRevealCompleted()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) = EngineTestHarness.CreateStrictHarness(fixture.DataSource!, tracks);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            const int summaryDurationMs = 5000;
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 1,
                connectionId: "conn-host",
                autoAdvance: true,
                summaryDurationMs: summaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);

            DisplayTokenResultDto display = await harness.Grains
                .GetGrain<IRoomGrain>(room.RoomCode)
                .GetOrRotateDisplayTokenAsync(hostId, room.HostToken, forceRotate: false);
            await harness.StageDisplay.JoinRoomAsDisplayAsync(room.RoomCode, display.DisplayToken, "conn-stage");
            for (int i = 1; i <= 12; i++)
            {
                await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
            }

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.Equal(RoomStatus.SongSummary, state!.Status);

            // Server starts at step 1 of 5 (12 players: #11-#12, #4-#10, #3, #2, #1)
            Assert.Equal(1, state.RevealedStepIndex);
            Assert.Equal(5, state.TotalRevealSteps);
            Assert.False(state.ScoreboardRevealCompleted);

            // Advance 4 reveal steps at 1500ms each -> step 5 completes reveal & broadcasts ScoreboardRevealCompleted
            for (int expectedStep = 2; expectedStep <= 5; expectedStep++)
            {
                time.Advance(TimeSpan.FromMilliseconds(1500));
                await harness.ProcessTickAsync();
                Assert.Equal(expectedStep, state.RevealedStepIndex);
            }

            Assert.True(state.ScoreboardRevealCompleted);
            Assert.Single(hub.GetByMethod("ScoreboardRevealCompleted"));
            Assert.Equal(4, hub.GetByMethod("ScoreboardStepUpdated").Count);

            // Holding for summaryDurationMs (4s < 5s -> STILL SongSummary)
            time.Advance(TimeSpan.FromSeconds(4));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.SongSummary, state.Status);

            // 5s hold elapsed since server finished revealing -> advances cleanly to Song 2
            time.Advance(TimeSpan.FromSeconds(1));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Buffering, state.Status);
            Assert.Equal(2, state.CurrentSongNumber);
        }
    }

    [Fact]
    public void SummaryTickDecisions_DefersWithoutHost_AndResetsTimerAfterFailure()
    {
        DateTimeOffset now = new(2026, 12, 13, 15, 40, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = new(
            "SUM1",
            hostId,
            "Host",
            SecurityGuards.HashHostToken("tok"),
            2,
            options: new RoomOptionsDto(
                new ScoringRulesDto(),
                new RevealRulesDto(),
                new MatchingRulesDto(),
                new PacingRulesDto(),
                AutoAdvanceEnabled: true,
                SummaryDurationMs: 5000));
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(5));
        RoomRoundConfig round = new(Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/m/1", "Title", "Title", "Artist", null, 0, 30000, 1, schedule.InitialTitleMask, schedule.InitialArtistMask, schedule);
        state.BeginBufferingRound(round);
        state.StartPlaying(now);
        state.CompleteActiveSong(RoomStatus.RoundSummary, now.AddSeconds(5));
        state.ScoreboardRevealCompleted = true;
        state.ScoreboardRevealCompletedAtUtc = now.AddSeconds(5);

        // With no connected host and another round remaining, auto-advance defers and resets the timer
        DateTimeOffset later = now.AddSeconds(15);
        Assert.True(SummaryTickDecisions.EvaluateSummaryTick(state, later) is DeferSummaryAction);
        Assert.Equal(later, state.RoundSummaryEnteredAtUtc);

        state.HostConnectionIds.Add("conn-host");
        Assert.True(SummaryTickDecisions.EvaluateSummaryTick(state, later.AddSeconds(1)) is AdvanceRoundSummaryAction advance && advance.HostUserId == hostId);
        Assert.True(state.IsAutoAdvancing);

        DateTimeOffset recovery = later.AddSeconds(2);
        SummaryTickDecisions.ResetAutoAdvanceAfterFailure(state, recovery);
        Assert.False(state.IsAutoAdvancing);
        Assert.Equal(recovery, state.RoundSummaryEnteredAtUtc);
    }

    [Fact]
    public async Task AutoAdvance_PerGrainTimer_AdvancesRoundSummaryWithoutGlobalTickLoop()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).UpdateRoomOptionsAsync(
                hostId,
                room.HostToken,
                new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 5000));

            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");

            // Per-grain timer or skip moves round to summary; force summary cleanly then let IGrainTimer advance to Round 2.
            await EngineTestUtilities.WaitUntilAsync(
                () => harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? s) && s!.Status == RoomStatus.RoundSummary,
                TimeSpan.FromSeconds(5));

            await harness.Flow.CompleteScoreboardRevealAsync(room.RoomCode, hostId, room.HostToken);
            time.Advance(TimeSpan.FromSeconds(6));

            await EngineTestUtilities.WaitUntilAsync(() => hub.GetByMethod("LoadTrack").Count >= 2, TimeSpan.FromSeconds(5));
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            Assert.Equal(2, state!.CurrentRoundNumber);
            Assert.Equal(RoomStatus.Buffering, state.Status);
        }
    }
}
