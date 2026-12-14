using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Musically.LoadTest;

public static class HttpMediaBurstRunner
{
    public static async Task<(double ColdWakeMs, double WarmHealthMs)> WakeAndProbeHealthAsync(
        HttpClient client,
        LoadTestOptions options,
        CancellationToken cancellationToken)
    {
        long coldStartTs = Stopwatch.GetTimestamp();
        double coldMs = 0;
        for (int attempt = 1; attempt <= 20; attempt++)
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(Math.Max(options.OperationTimeoutMs, 15000));
            try
            {
                using HttpResponseMessage response = await client.GetAsync($"{options.TargetUrl}/api/health", cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    coldMs = Stopwatch.GetElapsedTime(coldStartTs).TotalMilliseconds;
                    break;
                }
            }
            catch when (attempt < 20 && !cancellationToken.IsCancellationRequested)
            {
                // Retry while container wakes up from Railway sleepApplication.
            }

            await Task.Delay(500, cancellationToken);
        }

        long warmStartTs = Stopwatch.GetTimestamp();
        using (CancellationTokenSource warmCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            warmCts.CancelAfter(options.OperationTimeoutMs);
            using HttpResponseMessage warmResp = await client.GetAsync($"{options.TargetUrl}/api/health", warmCts.Token);
            warmResp.EnsureSuccessStatusCode();
        }

        double warmMs = Stopwatch.GetElapsedTime(warmStartTs).TotalMilliseconds;
        return (Math.Round(coldMs, 2), Math.Round(warmMs, 2));
    }

    public static async Task RunHttpAndMediaBurstsAsync(
        HttpClient client,
        LoadTestOptions options,
        LoadMetricsCollector metrics,
        CancellationToken cancellationToken)
    {
        await RunEndpointBurstAsync(
            client,
            metrics.GetOrCreate("HTTP:GET /api/health"),
            $"{options.TargetUrl}/api/health",
            rangeBytes: null,
            options.HttpRequestsPerEndpoint,
            options.HttpConcurrency,
            options.OperationTimeoutMs,
            HttpStatusCode.OK,
            cancellationToken);

        await RunEndpointBurstAsync(
            client,
            metrics.GetOrCreate("HTTP:GET /"),
            $"{options.TargetUrl}/",
            rangeBytes: null,
            options.HttpRequestsPerEndpoint,
            options.HttpConcurrency,
            options.OperationTimeoutMs,
            HttpStatusCode.OK,
            cancellationToken);

        await RunEndpointBurstAsync(
            client,
            metrics.GetOrCreate("HTTP:GET /api/music/providers"),
            $"{options.TargetUrl}/api/music/providers",
            rangeBytes: null,
            options.HttpRequestsPerEndpoint,
            options.HttpConcurrency,
            options.OperationTimeoutMs,
            HttpStatusCode.OK,
            cancellationToken);

        await RunEndpointBurstAsync(
            client,
            metrics.GetOrCreate("HTTP:GET /media/{demo} Range 206"),
            $"{options.TargetUrl}/media/00000000-0000-4000-8000-000000000001",
            rangeBytes: (0, 65535),
            Math.Min(options.HttpRequestsPerEndpoint, 150),
            Math.Min(options.HttpConcurrency, 48),
            options.OperationTimeoutMs,
            HttpStatusCode.PartialContent,
            cancellationToken);
    }

    private static async Task RunEndpointBurstAsync(
        HttpClient client,
        OperationMetricRecorder recorder,
        string url,
        (long From, long To)? rangeBytes,
        int totalRequests,
        int maxConcurrency,
        int timeoutMs,
        HttpStatusCode expectedStatus,
        CancellationToken cancellationToken)
    {
        using SemaphoreSlim gate = new(maxConcurrency, maxConcurrency);
        Task[] tasks = new Task[totalRequests];

        for (int i = 0; i < totalRequests; i++)
        {
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(cancellationToken);
                long startTs = Stopwatch.GetTimestamp();
                try
                {
                    using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    cts.CancelAfter(timeoutMs);

                    using HttpRequestMessage req = new(HttpMethod.Get, url);
                    if (rangeBytes.HasValue)
                    {
                        req.Headers.Range = new RangeHeaderValue(rangeBytes.Value.From, rangeBytes.Value.To);
                    }

                    using HttpResponseMessage resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    _ = await resp.Content.ReadAsByteArrayAsync(cts.Token);
                    long endTs = Stopwatch.GetTimestamp();
                    double elapsedMs = Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds;

                    if (resp.StatusCode == expectedStatus)
                    {
                        recorder.RecordSuccess(elapsedMs, startTs, endTs);
                    }
                    else
                    {
                        recorder.RecordFailure($"HttpStatus{(int)resp.StatusCode}", isTimeout: false, elapsedMs, startTs, endTs);
                    }
                }
                catch (Exception ex)
                {
                    long endTs = Stopwatch.GetTimestamp();
                    double elapsedMs = Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds;
                    recorder.RecordFailure(
                        LoadMetricsCollector.ClassifyException(ex),
                        LoadMetricsCollector.IsTimeoutException(ex),
                        elapsedMs,
                        startTs,
                        endTs);
                }
                finally
                {
                    gate.Release();
                }
            }, cancellationToken);
        }

        await Task.WhenAll(tasks);
    }
}
