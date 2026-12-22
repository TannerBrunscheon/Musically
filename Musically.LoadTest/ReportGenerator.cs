using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Musically.LoadTest;

public static class ReportGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string BuildMarkdownReport(LoadTestReport report)
    {
        StringBuilder sb = new();
        sb.AppendLine($"# Musically Load & Stress Report — {(report.Passed ? "PASS" : "FAIL")}");
        sb.AppendLine();
        sb.AppendLine($"- **Target:** `{report.TargetUrl}`");
        sb.AppendLine($"- **Mode:** `{report.ExecutedMode}`");
        sb.AppendLine($"- **Scale:** `{report.PlannedHosts}` Hosts + `{report.PlannedPlayers}` Players (`{report.PlannedHosts + report.PlannedPlayers}` concurrent clients)");
        sb.AppendLine($"- **Window:** {report.StartedAtUtc:yyyy-MM-dd HH:mm:ss} UTC -> {report.CompletedAtUtc:yyyy-MM-dd HH:mm:ss} UTC ({report.TotalDurationSeconds:F2}s)");
        sb.AppendLine();

        sb.AppendLine("## Operation Latencies, Throughput & Timeouts");
        sb.AppendLine();
        sb.AppendLine("| Operation | Total | Ok | Fail | Timeouts | Err % | p50 (ms) | p90 (ms) | p95 (ms) | p99 (ms) | Max (ms) | RPS |");
        sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (OperationMetricsSummary op in report.Operations)
        {
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| `{0}` | {1} | {2} | {3} | {4} | {5:F2}% | {6:F1} | {7:F1} | {8:F1} | {9:F1} | {10:F1} | {11:F1} |",
                op.Operation,
                op.TotalCount,
                op.SuccessCount,
                op.FailureCount,
                op.TimeoutCount,
                op.ErrorRatePercent,
                op.P50Ms,
                op.P90Ms,
                op.P95Ms,
                op.P99Ms,
                op.MaxMs,
                op.ThroughputOpsPerSec));
        }

        OperationMetricsSummary? guessRt = report.Operations.FirstOrDefault(o =>
            o.Operation.Equals("SubmitGuess:RoundTrip", StringComparison.Ordinal))
            ?? report.Operations.FirstOrDefault(o => o.Operation.Equals("SubmitGuess:Invoke", StringComparison.Ordinal));

        if (guessRt is not null && guessRt.TotalCount > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"### Latency Distribution — `{guessRt.Operation}`");
            sb.AppendLine();
            sb.AppendLine("| Bucket | Count | Share |");
            sb.AppendLine("| :--- | ---: | ---: |");
            foreach (LatencyBucketSummary bucket in guessRt.LatencyBuckets)
            {
                sb.AppendLine($"| `{bucket.Label}` | {bucket.Count} | {bucket.Percent:F1}% |");
            }
        }

        List<OperationMetricsSummary> errored = report.Operations.Where(o => o.ErrorBreakdown.Count > 0).ToList();
        if (errored.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Error & Timeout Breakdown");
            sb.AppendLine();
            foreach (OperationMetricsSummary op in errored)
            {
                string pairs = string.Join(", ", op.ErrorBreakdown.Select(kv => $"`{kv.Key}`={kv.Value}"));
                sb.AppendLine($"- **{op.Operation}:** {pairs}");
            }
        }

        if (report.RampSteps.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Scalability Ramp Sweep");
            sb.AppendLine();
            sb.AppendLine("| Rooms x Players | Connections | Connect p95 (ms) | Join p95 (ms) | Guess RT p95 (ms) | Timeouts | Failures | Err % |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (RampStepResultSummary step in report.RampSteps)
            {
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "| `{0}x{1}` | {2} | {3:F1} | {4:F1} | {5:F1} | {6} | {7} | {8:F2}% |",
                    step.Rooms,
                    step.PlayersPerRoom,
                    step.TotalConnections,
                    step.ConnectP95Ms,
                    step.JoinP95Ms,
                    step.GuessRoundTripP95Ms,
                    step.Timeouts,
                    step.Failures,
                    step.ErrorRatePercent));
            }
        }

        sb.AppendLine();
        sb.AppendLine("## SignalR Payload Budgets & Infrastructure Verification");
        sb.AppendLine();
        sb.AppendLine($"- **RevealCharacters (< 1 KB):** {report.Payloads.RevealMessageCount} msgs, p95 = `{report.Payloads.P95RevealBytes} B`, max = `{report.Payloads.MaxRevealBytes} B`, violations = `{report.Payloads.ViolationsOver1Kb}`");
        sb.AppendLine($"- **StageSummaryUpdated / Roster (< 4 KB):** {report.Payloads.StageSummaryAndRosterCount} msgs, max = `{report.Payloads.MaxSummaryOrRosterBytes} B`, violations = `{report.Payloads.ViolationsOver4Kb}`");
        if (report.Verification.ColdWakeLatencyMs.HasValue)
        {
            sb.AppendLine($"- **Cold-Start Health Latency:** `{report.Verification.ColdWakeLatencyMs.Value:F1} ms` (warm: `{report.Verification.WarmHealthLatencyMs ?? 0:F1} ms`)");
        }
        if (report.Verification.DbConnectionsBefore.HasValue)
        {
            sb.AppendLine($"- **Postgres Pool Connections (before / peak / after):** `{report.Verification.DbConnectionsBefore}` / `{report.Verification.DbConnectionsPeak}` / `{report.Verification.DbConnectionsAfter}`");
        }
        if (report.Verification.PersistedSolveRows.HasValue)
        {
            sb.AppendLine($"- **Solve DB Persistence Parity:** expected `{report.Verification.ExpectedSolveEvents}` vs persisted `{report.Verification.PersistedSolveRows}`, score parity = `{report.Verification.ScoreParityPassed}`");
        }
        if (report.Verification.CrashRecoveryMs.HasValue)
        {
            sb.AppendLine($"- **API Crash/Restart Recovery:** `{report.Verification.CrashRecoveryMs.Value:F0} ms` (`{(report.Verification.CrashRecoveryPassed == true ? "PASS" : "FAIL")}`)");
        }
        sb.AppendLine($"- **Runner Client ThreadPool / Memory:** minWorkers={report.Verification.ThreadPoolMinWorkerThreads}, maxWorkers={report.Verification.ThreadPoolMaxWorkerThreads}, peakRSS={report.Verification.ClientProcessPeakWorkingSetMb} MB");

        if (report.SlaViolations.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## SLA Findings");
            sb.AppendLine();
            foreach (string violation in report.SlaViolations)
            {
                sb.AppendLine($"- {violation}");
            }
        }

        return sb.ToString();
    }

    public static async Task WriteReportsAsync(
        LoadTestReport report,
        string? jsonOutputPath,
        string? markdownOutputPath,
        CancellationToken cancellationToken)
    {
        string markdown = BuildMarkdownReport(report);
        Console.WriteLine();
        Console.WriteLine(markdown);

        if (!string.IsNullOrWhiteSpace(jsonOutputPath))
        {
            string fullJson = Path.GetFullPath(jsonOutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullJson)!);
            await File.WriteAllTextAsync(fullJson, JsonSerializer.Serialize(report, JsonOptions), cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(markdownOutputPath))
        {
            string fullMd = Path.GetFullPath(markdownOutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullMd)!);
            await File.WriteAllTextAsync(fullMd, markdown, cancellationToken);
        }
    }
}
