using System.Diagnostics;

namespace Musically.LoadTest;

internal static class LoadTestCli
{
    public static async Task<int> Main(string[] args)
    {
        LoadTestOptions options = LoadTestOptions.Parse(args);

using CancellationTokenSource runCts = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    runCts.Cancel();
};

LoadTestMode resolvedMode = ResolveEffectiveMode(options);
DateTimeOffset startedAt = DateTimeOffset.UtcNow;
long runStartTs = Stopwatch.GetTimestamp();

LoadMetricsCollector metrics = new();
using HttpClient httpClient = new(new SocketsHttpHandler
{
    MaxConnectionsPerServer = Math.Max(256, options.HttpConcurrency * 2),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
});

(double coldWakeMs, double warmHealthMs) = await HttpMediaBurstRunner.WakeAndProbeHealthAsync(
    httpClient,
    options,
    runCts.Token);

if (resolvedMode == LoadTestMode.DemoGame)
{
    return await DemoGameRunner.RunAsync(options, runCts.Token);
}

await HttpMediaBurstRunner.RunHttpAndMediaBurstsAsync(
    httpClient,
    options,
    metrics,
    runCts.Token);

SwarmRunOutcome swarmOutcome = new(0, null, null, null, null, null, null, null);
List<RampStepResultSummary> rampSummaries = [];
int plannedHosts = 0;
int plannedPlayers = 0;

if (resolvedMode == LoadTestMode.RampSweep)
{
    string hostCookie = await CookieAuthHelper.ResolveOrMintHostCookieAsync(options, runCts.Token);
    IReadOnlyList<RampStepSpec> steps = options.RampSteps.Count > 0
        ? options.RampSteps
        : [new RampStepSpec(5, 20), new RampStepSpec(10, 50), new RampStepSpec(20, 50), new RampStepSpec(20, 100)];

    foreach (RampStepSpec step in steps)
    {
        LoadMetricsCollector stepMetrics = new();
        long stepStartTs = Stopwatch.GetTimestamp();
        swarmOutcome = await SignalRSwarmRunner.RunFullGameAsync(
            options with { CrashContainerName = null },
            hostCookie,
            step.Rooms,
            step.PlayersPerRoom,
            rounds: 1,
            stepMetrics,
            httpClient,
            runCts.Token);

        double stepSec = Stopwatch.GetElapsedTime(stepStartTs).TotalSeconds;
        IReadOnlyList<OperationMetricsSummary> ops = stepMetrics.BuildOperationsSummary(stepSec);
        OperationMetricsSummary? connectOp = ops.FirstOrDefault(o => o.Operation == "SignalR:PlayerConnect");
        OperationMetricsSummary? joinOp = ops.FirstOrDefault(o => o.Operation == "SignalR:JoinRoomAsPlayer");
        OperationMetricsSummary? guessOp = ops.FirstOrDefault(o => o.Operation == "SubmitGuess:RoundTrip");

        long stepTimeouts = ops.Sum(o => o.TimeoutCount);
        long stepFailures = ops.Sum(o => o.FailureCount);
        long stepTotals = Math.Max(1, ops.Sum(o => o.TotalCount));

        rampSummaries.Add(new RampStepResultSummary(
            step.Rooms,
            step.PlayersPerRoom,
            step.TotalConnections,
            connectOp?.P95Ms ?? 0,
            joinOp?.P95Ms ?? 0,
            guessOp?.P95Ms ?? 0,
            stepTimeouts,
            stepFailures,
            Math.Round((double)stepFailures / stepTotals * 100.0, 3)));

            metrics.MergeFrom(stepMetrics);

        plannedHosts = Math.Max(plannedHosts, step.Rooms);
        plannedPlayers = Math.Max(plannedPlayers, step.TotalPlayers);
    }
}
else if (resolvedMode == LoadTestMode.FullGame)
{
    string hostCookie = await CookieAuthHelper.ResolveOrMintHostCookieAsync(options, runCts.Token);
    plannedHosts = options.Rooms;
    plannedPlayers = options.Rooms * options.PlayersPerRoom;
    swarmOutcome = await SignalRSwarmRunner.RunFullGameAsync(
        options,
        hostCookie,
        options.Rooms,
        options.PlayersPerRoom,
        options.Rounds,
        metrics,
        httpClient,
        runCts.Token);
}
else if (resolvedMode == LoadTestMode.JoinExistingRooms)
{
    plannedHosts = options.RoomCodes.Count;
    plannedPlayers = options.RoomCodes.Count * options.PlayersPerRoom;
    await SignalRSwarmRunner.RunJoinExistingRoomsAsync(options, metrics, runCts.Token);
}
else
{
    plannedPlayers = options.PublicWsConnections;
    await SignalRSwarmRunner.RunPublicBurstAsync(options, metrics, runCts.Token);
}

DateTimeOffset completedAt = DateTimeOffset.UtcNow;
double totalSec = Stopwatch.GetElapsedTime(runStartTs).TotalSeconds;
IReadOnlyList<OperationMetricsSummary> operations = metrics.BuildOperationsSummary(totalSec);
PayloadBudgetSummary payloads = metrics.BuildPayloadSummary();

ThreadPool.GetMinThreads(out int minWorkers, out _);
ThreadPool.GetMaxThreads(out int maxWorkers, out _);
int peakRssMb = (int)(Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024));

List<string> slaViolations = EvaluateSlaViolations(options, operations, payloads, swarmOutcome);
bool passed = !options.EnableSlaGate || slaViolations.Count == 0;

LoadTestReport report = new(
    startedAt,
    completedAt,
    Math.Round(totalSec, 2),
    options.TargetUrl,
    resolvedMode.ToString(),
    plannedHosts,
    plannedPlayers,
    operations,
    payloads,
    new VerificationMetricsSummary(
        coldWakeMs,
        warmHealthMs,
        swarmOutcome.DbConnectionsBefore,
        swarmOutcome.DbConnectionsPeak,
        swarmOutcome.DbConnectionsAfter,
        swarmOutcome.ExpectedSolveEvents,
        swarmOutcome.PersistedSolveRows,
        swarmOutcome.ScoreParityPassed,
        swarmOutcome.CrashRecoveryMs,
        swarmOutcome.CrashRecoveryPassed,
        minWorkers,
        maxWorkers,
        peakRssMb),
    rampSummaries,
    slaViolations,
    passed);

        await ReportGenerator.WriteReportsAsync(report, options.JsonOutputPath, options.MarkdownOutputPath, runCts.Token);
        return passed ? 0 : 1;
    }

    private static LoadTestMode ResolveEffectiveMode(LoadTestOptions opts)
    {
        if (opts.Mode != LoadTestMode.Auto)
        {
            return opts.Mode;
        }

        if (!string.IsNullOrWhiteSpace(opts.HostCookie) || !string.IsNullOrWhiteSpace(opts.DbConnectionString))
        {
            return opts.RampSteps.Count > 0 ? LoadTestMode.RampSweep : LoadTestMode.FullGame;
        }

        if (opts.RoomCodes.Count > 0)
        {
            return LoadTestMode.JoinExistingRooms;
        }

        return LoadTestMode.PublicBurst;
    }

    private static List<string> EvaluateSlaViolations(
        LoadTestOptions opts,
        IReadOnlyList<OperationMetricsSummary> operations,
        PayloadBudgetSummary payloads,
        SwarmRunOutcome swarm)
    {
        List<string> violations = [];

        foreach (OperationMetricsSummary op in operations)
        {
            if (op.ErrorRatePercent > opts.MaxErrorPercent)
            {
                violations.Add(
                    $"`{op.Operation}` error rate {op.ErrorRatePercent:F2}% exceeded threshold {opts.MaxErrorPercent:F2}% (timeouts={op.TimeoutCount}, failures={op.FailureCount}).");
            }
        }

        OperationMetricsSummary? guessOp = operations.FirstOrDefault(o => o.Operation == "SubmitGuess:RoundTrip");
        if (guessOp is not null && guessOp.P95Ms > opts.GuessP95SlaMs)
        {
            violations.Add($"SubmitGuess p95 latency {guessOp.P95Ms:F1} ms exceeded {opts.GuessP95SlaMs:F1} ms SLA.");
        }

        OperationMetricsSummary? connectOp = operations.FirstOrDefault(o =>
            o.Operation is "SignalR:PlayerConnect" or "SignalR:PublicWsConnect");
        if (connectOp is not null && connectOp.P95Ms > opts.ConnectP95SlaMs)
        {
            violations.Add($"{connectOp.Operation} p95 latency {connectOp.P95Ms:F1} ms exceeded {opts.ConnectP95SlaMs:F1} ms SLA.");
        }

        if (payloads.ViolationsOver1Kb > 0)
        {
            violations.Add($"RevealCharacters payload exceeded 1 KB budget {payloads.ViolationsOver1Kb} times (max {payloads.MaxRevealBytes} B).");
        }

        if (payloads.ViolationsOver4Kb > 0)
        {
            violations.Add($"StageSummaryUpdated/RoomRosterUpdated payload exceeded 4 KB budget {payloads.ViolationsOver4Kb} times (max {payloads.MaxSummaryOrRosterBytes} B).");
        }

        if (swarm.ScoreParityPassed == false)
        {
            violations.Add(
                $"Database persistence mismatch: expected {swarm.ExpectedSolveEvents} solves, persisted {swarm.PersistedSolveRows}.");
        }

        if (swarm.CrashRecoveryPassed == false)
        {
            violations.Add($"API crash recovery failed (elapsed {swarm.CrashRecoveryMs:F0} ms).");
        }

        if (swarm.CrashRecoveryMs > 6000)
        {
            violations.Add($"API crash recovery took {swarm.CrashRecoveryMs:F0} ms (target < 6000 ms).");
        }

        return violations;
    }
}
