using System.Collections.Concurrent;
using System.Diagnostics;

namespace Musically.LoadTest;

public sealed record LatencyBucketSummary(string Label, long Count, double Percent);

public sealed record OperationMetricsSummary(
    string Operation,
    long TotalCount,
    long SuccessCount,
    long FailureCount,
    long TimeoutCount,
    double ErrorRatePercent,
    double MinMs,
    double P50Ms,
    double P75Ms,
    double P90Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double MeanMs,
    double ThroughputOpsPerSec,
    IReadOnlyDictionary<string, long> ErrorBreakdown,
    IReadOnlyList<LatencyBucketSummary> LatencyBuckets);

public sealed record PayloadBudgetSummary(
    long RevealMessageCount,
    int MaxRevealBytes,
    int P95RevealBytes,
    long ViolationsOver1Kb,
    long StageSummaryAndRosterCount,
    int MaxSummaryOrRosterBytes,
    long ViolationsOver4Kb);

public sealed record VerificationMetricsSummary(
    double? ColdWakeLatencyMs,
    double? WarmHealthLatencyMs,
    int? DbConnectionsBefore,
    int? DbConnectionsPeak,
    int? DbConnectionsAfter,
    long ExpectedSolveEvents,
    long? PersistedSolveRows,
    bool? ScoreParityPassed,
    double? CrashRecoveryMs,
    bool? CrashRecoveryPassed,
    int ThreadPoolMinWorkerThreads,
    int ThreadPoolMaxWorkerThreads,
    int ClientProcessPeakWorkingSetMb);

public sealed record RampStepResultSummary(
    int Rooms,
    int PlayersPerRoom,
    int TotalConnections,
    double ConnectP95Ms,
    double JoinP95Ms,
    double GuessRoundTripP95Ms,
    long Timeouts,
    long Failures,
    double ErrorRatePercent);

public sealed record LoadTestReport(
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    double TotalDurationSeconds,
    string TargetUrl,
    string ExecutedMode,
    int PlannedHosts,
    int PlannedPlayers,
    IReadOnlyList<OperationMetricsSummary> Operations,
    PayloadBudgetSummary Payloads,
    VerificationMetricsSummary Verification,
    IReadOnlyList<RampStepResultSummary> RampSteps,
    IReadOnlyList<string> SlaViolations,
    bool Passed);

public sealed class OperationMetricRecorder
{
    private readonly Lock _sync = new();
    private readonly List<double> _samplesMs = new(256);
    private readonly Dictionary<string, long> _errorCounts = new(StringComparer.Ordinal);
    private long _total;
    private long _succeeded;
    private long _failed;
    private long _timedOut;
    private long _firstStartTimestamp;
    private long _lastEndTimestamp;

    public string Name { get; }

    public OperationMetricRecorder(string name)
    {
        Name = name;
    }

    public void RecordSuccess(double elapsedMs, long startTimestamp = 0, long endTimestamp = 0)
    {
        lock (_sync)
        {
            _total++;
            _succeeded++;
            _samplesMs.Add(Math.Max(0, elapsedMs));
            UpdateWindow(startTimestamp, endTimestamp);
        }
    }

    public void RecordFailure(string category, bool isTimeout, double elapsedMs, long startTimestamp = 0, long endTimestamp = 0)
    {
        string normalized = string.IsNullOrWhiteSpace(category) ? "Other" : category.Trim();
        lock (_sync)
        {
            _total++;
            _failed++;
            if (isTimeout)
            {
                _timedOut++;
            }

            _samplesMs.Add(Math.Max(0, elapsedMs));
            _errorCounts[normalized] = _errorCounts.GetValueOrDefault(normalized) + 1;
            UpdateWindow(startTimestamp, endTimestamp);
        }
    }

    internal void MergeFrom(OperationMetricRecorder other)
    {
        List<double> otherSamples;
        Dictionary<string, long> otherErrors;
        long otherTotal, otherSucceeded, otherFailed, otherTimedOut, otherStart, otherEnd;
        lock (other._sync)
        {
            otherTotal = other._total;
            otherSucceeded = other._succeeded;
            otherFailed = other._failed;
            otherTimedOut = other._timedOut;
            otherSamples = [.. other._samplesMs];
            otherErrors = new Dictionary<string, long>(other._errorCounts, StringComparer.Ordinal);
            otherStart = other._firstStartTimestamp;
            otherEnd = other._lastEndTimestamp;
        }

        lock (_sync)
        {
            _total += otherTotal;
            _succeeded += otherSucceeded;
            _failed += otherFailed;
            _timedOut += otherTimedOut;
            _samplesMs.AddRange(otherSamples);
            foreach (KeyValuePair<string, long> kv in otherErrors)
            {
                _errorCounts[kv.Key] = _errorCounts.GetValueOrDefault(kv.Key) + kv.Value;
            }
            UpdateWindow(otherStart, otherEnd);
        }
    }

    public OperationMetricsSummary BuildSummary(double fallbackWindowSeconds)
    {
        List<double> sorted;
        Dictionary<string, long> errorsCopy;
        long total, succeeded, failed, timedOut, windowStart, windowEnd;

        lock (_sync)
        {
            total = _total;
            succeeded = _succeeded;
            failed = _failed;
            timedOut = _timedOut;
            sorted = [.. _samplesMs];
            errorsCopy = new Dictionary<string, long>(_errorCounts, StringComparer.Ordinal);
            windowStart = _firstStartTimestamp;
            windowEnd = _lastEndTimestamp;
        }

        sorted.Sort();
        double errorRate = total > 0 ? Math.Round((double)failed / total * 100.0, 3) : 0.0;

        double elapsedWindowSec = windowStart > 0 && windowEnd > windowStart
            ? (double)(windowEnd - windowStart) / Stopwatch.Frequency
            : fallbackWindowSeconds;
        double throughput = elapsedWindowSec > 0 && total > 0
            ? Math.Round(total / elapsedWindowSec, 2)
            : 0.0;

        double min = sorted.Count > 0 ? sorted[0] : 0;
        double max = sorted.Count > 0 ? sorted[^1] : 0;
        double mean = sorted.Count > 0 ? sorted.Average() : 0;

        return new OperationMetricsSummary(
            Name,
            total,
            succeeded,
            failed,
            timedOut,
            errorRate,
            Math.Round(min, 2),
            Math.Round(Percentile(sorted, 0.50), 2),
            Math.Round(Percentile(sorted, 0.75), 2),
            Math.Round(Percentile(sorted, 0.90), 2),
            Math.Round(Percentile(sorted, 0.95), 2),
            Math.Round(Percentile(sorted, 0.99), 2),
            Math.Round(max, 2),
            Math.Round(mean, 2),
            throughput,
            errorsCopy,
            BuildLatencyBuckets(sorted));
    }

    private void UpdateWindow(long startTimestamp, long endTimestamp)
    {
        if (startTimestamp <= 0 || endTimestamp <= 0)
        {
            return;
        }

        if (_firstStartTimestamp == 0 || startTimestamp < _firstStartTimestamp)
        {
            _firstStartTimestamp = startTimestamp;
        }

        if (endTimestamp > _lastEndTimestamp)
        {
            _lastEndTimestamp = endTimestamp;
        }
    }

    internal static double Percentile(IReadOnlyList<double> sorted, double quantile)
    {
        if (sorted.Count == 0)
        {
            return 0.0;
        }

        if (sorted.Count == 1)
        {
            return sorted[0];
        }

        double index = (sorted.Count - 1) * Math.Clamp(quantile, 0.0, 1.0);
        int lower = (int)Math.Floor(index);
        int upper = (int)Math.Ceiling(index);
        if (lower == upper)
        {
            return sorted[lower];
        }

        double fraction = index - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }

    private static IReadOnlyList<LatencyBucketSummary> BuildLatencyBuckets(IReadOnlyList<double> sorted)
    {
        (string Label, double UpperExclusive)[] buckets =
        [
            ("<10ms", 10.0),
            ("10-25ms", 25.0),
            ("25-50ms", 50.0),
            ("50-100ms", 100.0),
            ("100-250ms", 250.0),
            ("250-500ms", 500.0),
            ("500-1000ms", 1000.0),
            (">=1000ms", double.PositiveInfinity)
        ];

        long[] counts = new long[buckets.Length];
        foreach (double sample in sorted)
        {
            for (int i = 0; i < buckets.Length; i++)
            {
                if (sample < buckets[i].UpperExclusive)
                {
                    counts[i]++;
                    break;
                }
            }
        }

        double total = Math.Max(1, sorted.Count);
        LatencyBucketSummary[] summary = new LatencyBucketSummary[buckets.Length];
        for (int i = 0; i < buckets.Length; i++)
        {
            summary[i] = new LatencyBucketSummary(
                buckets[i].Label,
                counts[i],
                sorted.Count == 0 ? 0.0 : Math.Round(counts[i] / total * 100.0, 1));
        }

        return summary;
    }
}

public sealed class LoadMetricsCollector
{
    private readonly ConcurrentDictionary<string, OperationMetricRecorder> _recorders = new(StringComparer.Ordinal);
    private readonly Lock _payloadLock = new();
    private readonly List<int> _revealSizes = [];
    private readonly List<int> _summarySizes = [];
    private long _violationsOver1Kb;
    private long _violationsOver4Kb;

    public OperationMetricRecorder GetOrCreate(string operation) =>
        _recorders.GetOrAdd(operation, static name => new OperationMetricRecorder(name));

    public void MergeFrom(LoadMetricsCollector other)
    {
        foreach (KeyValuePair<string, OperationMetricRecorder> kv in other._recorders)
        {
            OperationMetricRecorder target = GetOrCreate(kv.Key);
            target.MergeFrom(kv.Value);
        }

        lock (other._payloadLock)
        {
            lock (_payloadLock)
            {
                _revealSizes.AddRange(other._revealSizes);
                _summarySizes.AddRange(other._summarySizes);
                _violationsOver1Kb += other._violationsOver1Kb;
                _violationsOver4Kb += other._violationsOver4Kb;
            }
        }
    }

    public void RecordRevealPayloadBytes(int byteCount)
    {
        lock (_payloadLock)
        {
            _revealSizes.Add(byteCount);
            if (byteCount >= 1024)
            {
                _violationsOver1Kb++;
            }
        }
    }

    public void RecordStageSummaryOrRosterPayloadBytes(int byteCount)
    {
        lock (_payloadLock)
        {
            _summarySizes.Add(byteCount);
            if (byteCount >= 4096)
            {
                _violationsOver4Kb++;
            }
        }
    }

    public IReadOnlyList<OperationMetricsSummary> BuildOperationsSummary(double totalDurationSeconds) =>
        _recorders.Values
            .Select(r => r.BuildSummary(totalDurationSeconds))
            .OrderBy(s => s.Operation, StringComparer.Ordinal)
            .ToArray();

    public PayloadBudgetSummary BuildPayloadSummary()
    {
        List<int> reveals;
        List<int> summaries;
        long v1k, v4k;
        lock (_payloadLock)
        {
            reveals = [.. _revealSizes];
            summaries = [.. _summarySizes];
            v1k = _violationsOver1Kb;
            v4k = _violationsOver4Kb;
        }

        reveals.Sort();
        int p95Reveal = reveals.Count == 0
            ? 0
            : (int)Math.Round(OperationMetricRecorder.Percentile(reveals.Select(x => (double)x).ToArray(), 0.95));

        return new PayloadBudgetSummary(
            reveals.Count,
            reveals.Count == 0 ? 0 : reveals[^1],
            p95Reveal,
            v1k,
            summaries.Count,
            summaries.Count == 0 ? 0 : summaries.Max(),
            v4k);
    }

    public static string ClassifyException(Exception ex) =>
        ex switch
        {
            OperationCanceledException or TimeoutException => "Timeout",
            HttpRequestException hre when (int?)hre.StatusCode == 429 => "HttpStatus429",
            HttpRequestException hre when (int?)hre.StatusCode >= 500 => $"HttpStatus{(int)hre.StatusCode!}",
            HttpRequestException hre when hre.StatusCode.HasValue => $"HttpStatus{(int)hre.StatusCode.Value}",
            HttpRequestException => "HttpTransportError",
            _ when ex.Message.Contains("closed", StringComparison.OrdinalIgnoreCase) => "ConnectionClosed",
            _ when ex.GetType().Name.Contains("HubException", StringComparison.OrdinalIgnoreCase) => "HubException",
            _ when ex.GetType().Name.Contains("WebSocket", StringComparison.OrdinalIgnoreCase) => "WebSocketError",
            _ => ex.GetType().Name
        };

    public static bool IsTimeoutException(Exception ex) =>
        ex is OperationCanceledException or TimeoutException ||
        (ex.InnerException is not null && IsTimeoutException(ex.InnerException));
}
