using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.LoadTest;

namespace Musically.Tests;

public sealed class LoadTestHarnessTests
{
    [Fact]
    public void LoadMetricsCollector_ComputesPercentilesBucketsAndTimeoutBreakdowns()
    {
        LoadMetricsCollector collector = new();
        OperationMetricRecorder rec = collector.GetOrCreate("SubmitGuess:RoundTrip");

        for (int i = 1; i <= 100; i++)
        {
            rec.RecordSuccess(i);
        }

        rec.RecordFailure("Timeout", isTimeout: true, 8000);
        rec.RecordFailure("HubException", isTimeout: false, 150);

        IReadOnlyList<OperationMetricsSummary> summaries = collector.BuildOperationsSummary(10.0);
        OperationMetricsSummary summary = Assert.Single(summaries);

        Assert.Equal(102, summary.TotalCount);
        Assert.Equal(100, summary.SuccessCount);
        Assert.Equal(2, summary.FailureCount);
        Assert.Equal(1, summary.TimeoutCount);
        Assert.Equal(1, summary.ErrorBreakdown["Timeout"]);
        Assert.Equal(1, summary.ErrorBreakdown["HubException"]);
        Assert.True(summary.P95Ms >= 95.0);
        Assert.Equal(8000.0, summary.MaxMs);

        collector.RecordRevealPayloadBytes(420);
        collector.RecordRevealPayloadBytes(1400);
        collector.RecordStageSummaryOrRosterPayloadBytes(3500);
        PayloadBudgetSummary payload = collector.BuildPayloadSummary();
        Assert.Equal(2, payload.RevealMessageCount);
        Assert.Equal(1, payload.ViolationsOver1Kb);
        Assert.Equal(0, payload.ViolationsOver4Kb);
        Assert.Equal(1, payload.StageSummaryAndRosterCount);
    }

    [Fact]
    public void DemoTrackMaskResolver_IdentifiesAllDemoTracksByPlaybackUriAndMaskShape()
    {
        ResolvedDemoAnswer? byUri = DemoTrackMaskResolver.TryResolveFromPlaybackUri("/media/00000000-0000-4000-8000-000000000004");
        Assert.NotNull(byUri);
        Assert.Equal("Paper Lanterns", byUri.CleanTitle);
        Assert.Equal("glass & cedar", byUri.ArtistName);

        ResolvedDemoAnswer? byMask = DemoTrackMaskResolver.TryResolveFromMasks("________ _______", "______ _______");
        Assert.NotNull(byMask);
        Assert.Equal("Midnight Skyline", byMask.CleanTitle);
        Assert.Equal("Sample Quartet", byMask.ArtistName);

        string updatedArtist = DemoTrackMaskResolver.ApplyReveals(
            "_____ & _____",
            [new CharRevealDto(0, 'g', RevealTarget.Artist), new CharRevealDto(0, 'X', RevealTarget.Title)],
            RevealTarget.Artist);
        Assert.Equal("g____ & _____", updatedArtist);
    }

    [Fact]
    public void LoadTestOptions_ParsesRampStepsRoomCodesAndModes()
    {
        LoadTestOptions opts = LoadTestOptions.Parse(
        [
            "--target-url", "https://musically-test.northforty.dev/",
            "--ramp-steps", "5x20,10x50,20x100",
            "--room-codes", "ab12, cd34",
            "--burst-window-ms", "1500",
            "--enable-sla-gate", "false"
        ]);

        Assert.Equal("https://musically-test.northforty.dev", opts.TargetUrl);
        Assert.Equal(LoadTestMode.RampSweep, opts.Mode);
        Assert.Equal(3, opts.RampSteps.Count);
        Assert.Equal(2020, opts.RampSteps[2].TotalConnections);
        Assert.Equal(["AB12", "CD34"], opts.RoomCodes);
        Assert.Equal(1500, opts.GuessBurstWindowMs);
        Assert.False(opts.EnableSlaGate);
    }

    [Fact]
    public void LoadTestOptions_ParsesDemoGameAndSingleRoomCodeAlias()
    {
        LoadTestOptions opts = LoadTestOptions.Parse(
        [
            "--mode", "demo-game",
            "--room-code", "k9p2",
            "--bots", "18",
            "--songs-per-round", "4",
            "--lobby-wait-seconds", "45",
            "--summary-ms", "6000",
            "--no-wait"
        ]);

        Assert.Equal(LoadTestMode.DemoGame, opts.Mode);
        Assert.Equal(5, opts.Rounds);
        Assert.Equal(4, opts.SongsPerRound);
        Assert.Equal(["K9P2"], opts.RoomCodes);
        Assert.Equal(18, opts.DemoBotCount);
        Assert.Equal(45, opts.DemoLobbyWaitSeconds);
        Assert.Equal(6000, opts.DemoRoundSummaryPauseMs);
        Assert.True(opts.DemoNoWait);

        Assert.Equal(
            "http://127.0.0.1:8080/stage/K9P2?dt=tok%2B1",
            DemoGameRunner.BuildStageUrl("http://127.0.0.1:8080/", "k9p2", "tok+1"));
        Assert.Null(DemoGameRunner.BuildStageUrl("http://127.0.0.1:8080", "K9P2", null));
    }

    [Fact]
    public void DemoBotScheduleBuilder_DistributesTiersAnswersAndCustomPlaylistProbes()
    {
        IReadOnlyList<DemoBotProfile> profiles = DemoBotScheduleBuilder.BuildProfiles(15);
        Assert.Equal(15, profiles.Count);
        Assert.Contains(profiles, p => p.Tier == DemoBotTier.Fast);
        Assert.Contains(profiles, p => p.Tier == DemoBotTier.Balanced);
        Assert.Contains(profiles, p => p.Tier == DemoBotTier.Casual);
        Assert.Contains(profiles, p => !p.SolvesBoth);

        ResolvedDemoAnswer answer = new("Midnight Skyline", "Sample Quartet");
        HashSet<string> firstTargets = [];
        foreach (DemoBotProfile profile in profiles)
        {
            IReadOnlyList<DemoGuessStep> schedule = DemoBotScheduleBuilder.BuildRoundSchedule(profile, answer, roundNumber: 1);
            Assert.NotEmpty(schedule);

            for (int i = 0; i < schedule.Count; i++)
            {
                Assert.True(schedule[i].Delay >= TimeSpan.FromMilliseconds(4500));
                Assert.True(schedule[i].Delay < TimeSpan.FromMilliseconds(58000));
                if (i > 0)
                {
                    Assert.True(schedule[i].Delay >= schedule[i - 1].Delay);
                }
            }

            DemoGuessStep firstAnswer = schedule.First(s => !s.IsProbe);
            firstTargets.Add(firstAnswer.GuessText);
        }

        Assert.Contains("Midnight Skyline", firstTargets);
        Assert.Contains("Sample Quartet", firstTargets);

        // Non-demo playlists emit harmless probe guesses without crashing.
        IReadOnlyList<DemoGuessStep> unknownPlaylistSchedule = DemoBotScheduleBuilder.BuildRoundSchedule(profiles[0], knownAnswer: null, roundNumber: 2);
        Assert.NotEmpty(unknownPlaylistSchedule);
        Assert.All(unknownPlaylistSchedule, step => Assert.True(step.IsProbe));

        // Generator guarantees unique case-insensitive music-themed usernames even at 100 players/room.
        IReadOnlyList<string> batch = GuestUsernameGenerator.GenerateUniqueRoomCandidates(100);
        Assert.Equal(100, batch.Count);
        Assert.Equal(100, batch.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(batch, n => Assert.InRange(n.Length, 3, 40));
    }
}
