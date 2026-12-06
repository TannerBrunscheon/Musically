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
        collector.RecordSummaryOrRosterPayloadBytes(3500);
        PayloadBudgetSummary payload = collector.BuildPayloadSummary();
        Assert.Equal(2, payload.RevealMessageCount);
        Assert.Equal(1, payload.ViolationsOver1Kb);
        Assert.Equal(0, payload.ViolationsOver4Kb);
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
}
