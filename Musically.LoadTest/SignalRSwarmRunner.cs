using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Auth;
using Musically.API.Contracts;
using Npgsql;

namespace Musically.LoadTest;

public sealed record SwarmRunOutcome(
    long ExpectedSolveEvents,
    int? DbConnectionsBefore,
    int? DbConnectionsPeak,
    int? DbConnectionsAfter,
    long? PersistedSolveRows,
    bool? ScoreParityPassed,
    double? CrashRecoveryMs,
    bool? CrashRecoveryPassed);

internal sealed class SimulatedPlayerClient : IAsyncDisposable
{
    private readonly string _origin;
    private readonly OperationMetricRecorder _connectRecorder;
    private readonly OperationMetricRecorder _joinRecorder;
    private readonly OperationMetricRecorder _guessRtRecorder;
    private readonly OperationMetricRecorder _guessWrongRecorder;
    private readonly OperationMetricRecorder _reconnectRecorder;
    private readonly OperationMetricRecorder _chatBurstRecorder;
    private readonly LoadMetricsCollector _metrics;
    private readonly int _connectTimeoutMs;
    private readonly int _opTimeoutMs;

    private HubConnection? _connection;
    private readonly object _tcsLock = new();
    private TaskCompletionSource<(bool Accepted, string Info, int Points, long EndTs)>? _pendingGuessTcs;
    private TaskCompletionSource<RoomSyncSnapshotDto>? _pendingSyncTcs;

    public string PlayerSessionId { get; } = Guid.NewGuid().ToString("D").ToLowerInvariant();
    public string DisplayName { get; }
    public string RoomCode { get; }

    public Guid? CurrentRoundId { get; private set; }
    public string CurrentTitleMask { get; private set; } = string.Empty;
    public string CurrentArtistMask { get; private set; } = string.Empty;
    public bool HasSolvedArtist { get; private set; }
    public bool HasSolvedTitle { get; private set; }
    public long ExpectedTotalScore { get; set; }
    public long SuccessfulSolveEvents { get; private set; }

    public event Action<Guid, string, string>? OnRoundStartedInfo;

    public SimulatedPlayerClient(
        string origin,
        string roomCode,
        string displayName,
        LoadMetricsCollector metrics,
        int connectTimeoutMs,
        int opTimeoutMs)
    {
        _origin = origin;
        RoomCode = roomCode;
        DisplayName = displayName;
        _metrics = metrics;
        _connectTimeoutMs = connectTimeoutMs;
        _opTimeoutMs = opTimeoutMs;
        _connectRecorder = metrics.GetOrCreate("SignalR:PlayerConnect");
        _joinRecorder = metrics.GetOrCreate("SignalR:JoinRoomAsPlayer");
        _guessRtRecorder = metrics.GetOrCreate("SubmitGuess:RoundTrip");
        _guessWrongRecorder = metrics.GetOrCreate("SubmitGuess:WrongWave");
        _reconnectRecorder = metrics.GetOrCreate("SignalR:PlayerReconnect");
        _chatBurstRecorder = metrics.GetOrCreate("SignalR:ChatPublicBurst");
    }

    public async Task ConnectAndJoinAsync(string hubUrl, CancellationToken cancellationToken)
    {
        await ConnectCoreAsync(hubUrl, _connectRecorder, cancellationToken);
        await JoinCoreAsync(_joinRecorder, cancellationToken);
    }

    public async Task ReconnectAndSyncAsync(string hubUrl, CancellationToken cancellationToken)
    {
        long startTs = Stopwatch.GetTimestamp();
        try
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_opTimeoutMs);

            _connection = BuildConnection(hubUrl);
            await _connection.StartAsync(cts.Token);

            TaskCompletionSource<RoomSyncSnapshotDto> syncTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_tcsLock)
            {
                _pendingSyncTcs = syncTcs;
            }

            await _connection.InvokeAsync("JoinRoomAsPlayer", RoomCode, PlayerSessionId, DisplayName, cts.Token);
            RoomSyncSnapshotDto snapshot = await syncTcs.Task.WaitAsync(cts.Token);
            ApplySnapshot(snapshot);

            long endTs = Stopwatch.GetTimestamp();
            _reconnectRecorder.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            _reconnectRecorder.RecordFailure(
                LoadMetricsCollector.ClassifyException(ex),
                LoadMetricsCollector.IsTimeoutException(ex),
                Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                startTs,
                endTs);
        }
    }

    public async Task SendPublicChatAsync(string messageText, CancellationToken cancellationToken)
    {
        if (_connection is null || _connection.State != HubConnectionState.Connected)
        {
            _chatBurstRecorder.RecordFailure("NotConnected", isTimeout: false, 0);
            return;
        }

        long startTs = Stopwatch.GetTimestamp();
        try
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_opTimeoutMs);
            await _connection.InvokeAsync("SendRoomChatMessage", RoomCode, PlayerSessionId, messageText, 0, cts.Token);
            long endTs = Stopwatch.GetTimestamp();
            _chatBurstRecorder.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            _chatBurstRecorder.RecordFailure(
                LoadMetricsCollector.ClassifyException(ex),
                LoadMetricsCollector.IsTimeoutException(ex),
                Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                startTs,
                endTs);
        }
    }

    public async Task SubmitGuessAsync(
        Guid roundId,
        string guessText,
        bool expectAccepted,
        CancellationToken cancellationToken)
    {
        OperationMetricRecorder recorder = expectAccepted ? _guessRtRecorder : _guessWrongRecorder;
        if (_connection is null || _connection.State != HubConnectionState.Connected)
        {
            recorder.RecordFailure("NotConnected", isTimeout: false, 0);
            return;
        }

        TaskCompletionSource<(bool Accepted, string Info, int Points, long EndTs)> tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_tcsLock)
        {
            _pendingGuessTcs = tcs;
        }

        long startTs = Stopwatch.GetTimestamp();
        try
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_opTimeoutMs);

            await _connection.InvokeAsync("SubmitGuess", RoomCode, PlayerSessionId, roundId, guessText, cts.Token);
            (bool accepted, string info, int points, long callbackTs) = await tcs.Task.WaitAsync(cts.Token);
            long endTs = callbackTs > startTs ? callbackTs : Stopwatch.GetTimestamp();
            double elapsedMs = Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds;

            if (expectAccepted && !accepted)
            {
                recorder.RecordFailure($"UnexpectedReject:{info}", isTimeout: false, elapsedMs, startTs, endTs);
            }
            else if (!expectAccepted && accepted)
            {
                recorder.RecordFailure("UnexpectedAccept", isTimeout: false, elapsedMs, startTs, endTs);
            }
            else
            {
                recorder.RecordSuccess(elapsedMs, startTs, endTs);
                if (accepted)
                {
                    ExpectedTotalScore += points;
                    SuccessfulSolveEvents++;
                }
            }
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            recorder.RecordFailure(
                LoadMetricsCollector.ClassifyException(ex),
                LoadMetricsCollector.IsTimeoutException(ex),
                Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                startTs,
                endTs);
        }
    }

    private async Task ConnectCoreAsync(string hubUrl, OperationMetricRecorder recorder, CancellationToken cancellationToken)
    {
        long startTs = Stopwatch.GetTimestamp();
        try
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_connectTimeoutMs);
            _connection = BuildConnection(hubUrl);
            await _connection.StartAsync(cts.Token);
            long endTs = Stopwatch.GetTimestamp();
            recorder.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            recorder.RecordFailure(
                LoadMetricsCollector.ClassifyException(ex),
                LoadMetricsCollector.IsTimeoutException(ex),
                Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                startTs,
                endTs);
            throw;
        }
    }

    private async Task JoinCoreAsync(OperationMetricRecorder recorder, CancellationToken cancellationToken)
    {
        if (_connection is null)
        {
            recorder.RecordFailure("NoConnection", isTimeout: false, 0);
            return;
        }

        TaskCompletionSource<RoomSyncSnapshotDto> syncTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_tcsLock)
        {
            _pendingSyncTcs = syncTcs;
        }

        long startTs = Stopwatch.GetTimestamp();
        try
        {
            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_opTimeoutMs);
            await _connection.InvokeAsync("JoinRoomAsPlayer", RoomCode, PlayerSessionId, DisplayName, cts.Token);
            RoomSyncSnapshotDto snapshot = await syncTcs.Task.WaitAsync(cts.Token);
            ApplySnapshot(snapshot);
            long endTs = Stopwatch.GetTimestamp();
            recorder.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            recorder.RecordFailure(
                LoadMetricsCollector.ClassifyException(ex),
                LoadMetricsCollector.IsTimeoutException(ex),
                Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                startTs,
                endTs);
        }
    }

    private HubConnection BuildConnection(string hubUrl)
    {
        HubConnection conn = new HubConnectionBuilder()
            .WithUrl(hubUrl, http =>
            {
                http.Transports = HttpTransportType.WebSockets;
                http.SkipNegotiation = true;
                http.Headers["Origin"] = _origin;
            })
            .Build();

        conn.On<RoomSyncSnapshotDto>("FullStateSync", snap =>
        {
            ApplySnapshot(snap);
            lock (_tcsLock)
            {
                _pendingSyncTcs?.TrySetResult(snap);
            }
        });

        conn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, _, _, titleMask, artistMask, _) =>
        {
            CurrentRoundId = roundId;
            CurrentTitleMask = titleMask;
            CurrentArtistMask = artistMask;
            HasSolvedArtist = false;
            HasSolvedTitle = false;
            OnRoundStartedInfo?.Invoke(roundId, titleMask, artistMask);
        });

        conn.On<Guid, IReadOnlyList<CharRevealDto>>("RevealCharacters", (roundId, reveals) =>
        {
            if (roundId == CurrentRoundId)
            {
                CurrentTitleMask = DemoTrackMaskResolver.ApplyReveals(CurrentTitleMask, reveals, RevealTarget.Title);
                CurrentArtistMask = DemoTrackMaskResolver.ApplyReveals(CurrentArtistMask, reveals, RevealTarget.Artist);
            }
        });

        conn.On<Guid, string, int, int, int, bool>("GuessAccepted", (roundId, target, points, _, _, fullySolved) =>
        {
            long nowTs = Stopwatch.GetTimestamp();
            if (roundId == CurrentRoundId)
            {
                if (string.Equals(target, "artist", StringComparison.OrdinalIgnoreCase))
                {
                    HasSolvedArtist = true;
                }
                else
                {
                    HasSolvedTitle = true;
                }

                if (fullySolved)
                {
                    HasSolvedArtist = true;
                    HasSolvedTitle = true;
                }
            }

            lock (_tcsLock)
            {
                _pendingGuessTcs?.TrySetResult((true, target, points, nowTs));
            }
        });

        conn.On<Guid, string, int>("GuessRejected", (_, reason, _) =>
        {
            long nowTs = Stopwatch.GetTimestamp();
            lock (_tcsLock)
            {
                _pendingGuessTcs?.TrySetResult((false, reason, 0, nowTs));
            }
        });

        return conn;
    }

    private void ApplySnapshot(RoomSyncSnapshotDto snap)
    {
        CurrentRoundId = snap.CurrentRoundId;
        CurrentTitleMask = snap.CurrentTitleMask ?? string.Empty;
        CurrentArtistMask = snap.CurrentArtistMask ?? string.Empty;
        HasSolvedTitle = snap.HasSolvedTitle;
        HasSolvedArtist = snap.HasSolvedArtist;
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch
            {
                // Ignore teardown races on load connections.
            }
        }
    }
}

internal sealed class SimulatedHostClient : IAsyncDisposable
{
    private readonly string _origin;
    private readonly string _hostCookieValue;
    private readonly LoadMetricsCollector _metrics;
    private readonly int _connectTimeoutMs;
    private readonly int _opTimeoutMs;
    private readonly bool _samplePayloads;

    private HubConnection? _connection;
    private HubConnection? _stageConnection;
    private readonly object _tcsLock = new();
    private TaskCompletionSource<(Guid RoundId, string PlaybackUri, int StartOffsetMs, int DurationMs)>? _loadTrackTcs;
    private TaskCompletionSource<(Guid RoundId, string TitleMask, string ArtistMask)>? _roundStartedTcs;
    private TaskCompletionSource<Guid>? _stageSummaryTcs;

    public string HostName { get; }
    public string? RoomCode { get; private set; }
    public string? HostToken { get; private set; }

    public SimulatedHostClient(
        string origin,
        string hostCookieValue,
        string hostName,
        LoadMetricsCollector metrics,
        int connectTimeoutMs,
        int opTimeoutMs,
        bool samplePayloads)
    {
        _origin = origin;
        _hostCookieValue = hostCookieValue;
        HostName = hostName;
        _metrics = metrics;
        _connectTimeoutMs = connectTimeoutMs;
        _opTimeoutMs = opTimeoutMs;
        _samplePayloads = samplePayloads;
    }

    public async Task ConnectAndCreateRoomAsync(string hubUrl, int totalRounds, CancellationToken cancellationToken)
    {
        OperationMetricRecorder connectRec = _metrics.GetOrCreate("SignalR:HostConnect");
        OperationMetricRecorder createRec = _metrics.GetOrCreate("SignalR:CreateGameRoom");

        long startTs = Stopwatch.GetTimestamp();
        using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            cts.CancelAfter(_connectTimeoutMs);
            _connection = BuildConnection(hubUrl);
            try
            {
                await _connection.StartAsync(cts.Token);
                long endTs = Stopwatch.GetTimestamp();
                connectRec.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
            }
            catch (Exception ex)
            {
                long endTs = Stopwatch.GetTimestamp();
                connectRec.RecordFailure(LoadMetricsCollector.ClassifyException(ex), LoadMetricsCollector.IsTimeoutException(ex), Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
                throw;
            }
        }

        long createTs = Stopwatch.GetTimestamp();
        using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            cts.CancelAfter(_opTimeoutMs);
            try
            {
                CreateRoomResultDto result = await _connection.InvokeAsync<CreateRoomResultDto>(
                    "CreateGameRoom",
                    HostName,
                    Math.Clamp(totalRounds, 1, 20),
                    1,
                    "local",
                    null,
                    null,
                    0,
                    (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null,
                    cts.Token);
                RoomCode = result.RoomCode;
                HostToken = result.HostToken;
                if (!string.IsNullOrWhiteSpace(result.DisplayToken))
                {
                    _stageConnection = BuildConnection(hubUrl);
                    await _stageConnection.StartAsync(cts.Token);
                    await _stageConnection.InvokeAsync("JoinRoomAsDisplay", result.RoomCode, result.DisplayToken, cts.Token);
                }
                long endTs = Stopwatch.GetTimestamp();
                createRec.RecordSuccess(Stopwatch.GetElapsedTime(createTs, endTs).TotalMilliseconds, createTs, endTs);
            }
            catch (Exception ex)
            {
                long endTs = Stopwatch.GetTimestamp();
                createRec.RecordFailure(LoadMetricsCollector.ClassifyException(ex), LoadMetricsCollector.IsTimeoutException(ex), Stopwatch.GetElapsedTime(createTs, endTs).TotalMilliseconds, createTs, endTs);
                throw;
            }
        }
    }

    public async Task<(Guid RoundId, ResolvedDemoAnswer Answer)> StartAndConfirmRoundAsync(CancellationToken cancellationToken)
    {
        if (_connection is null || string.IsNullOrEmpty(RoomCode) || string.IsNullOrEmpty(HostToken))
        {
            throw new InvalidOperationException("Host must create a room before starting a round.");
        }

        OperationMetricRecorder startRec = _metrics.GetOrCreate("SignalR:StartAndConfirmRound");
        TaskCompletionSource<(Guid RoundId, string PlaybackUri, int StartOffsetMs, int DurationMs)> loadTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string TitleMask, string ArtistMask)> startedTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Guid> stageSummaryTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_tcsLock)
        {
            _loadTrackTcs = loadTcs;
            _roundStartedTcs = startedTcs;
            _stageSummaryTcs = stageSummaryTcs;
        }

        long startTs = Stopwatch.GetTimestamp();
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_opTimeoutMs);

        try
        {
            await _connection.InvokeAsync("StartNextRound", RoomCode, HostToken, cts.Token);
            (Guid roundId, string uri, _, _) = await loadTcs.Task.WaitAsync(cts.Token);

            await _connection.InvokeAsync("ConfirmPlaybackStarted", RoomCode, HostToken, roundId, cts.Token);
            (Guid startedId, string titleMask, string artistMask) = await startedTcs.Task.WaitAsync(cts.Token);

            long endTs = Stopwatch.GetTimestamp();
            startRec.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);

            ResolvedDemoAnswer answer = DemoTrackMaskResolver.TryResolveFromPlaybackUri(uri)
                ?? DemoTrackMaskResolver.TryResolveFromMasks(titleMask, artistMask)
                ?? throw new InvalidOperationException($"Unable to resolve answer for loaded track URI '{uri}'.");

            return (startedId, answer);
        }
        catch (Exception ex)
        {
            long endTs = Stopwatch.GetTimestamp();
            startRec.RecordFailure(LoadMetricsCollector.ClassifyException(ex), LoadMetricsCollector.IsTimeoutException(ex), Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
            throw;
        }
    }

    public Task<Guid> WaitForStageSummaryUpdatedAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<Guid>? tcs;
        lock (_tcsLock)
        {
            tcs = _stageSummaryTcs;
        }

        return tcs is not null ? tcs.Task.WaitAsync(cancellationToken) : Task.FromResult(Guid.Empty);
    }

    public async Task ReconnectAndRecoverAfterCrashAsync(string hubUrl, Guid roundId, CancellationToken cancellationToken)
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        _connection = BuildConnection(hubUrl);
        await _connection.StartAsync(cancellationToken);

        CreateRoomResultDto creds = await _connection.InvokeAsync<CreateRoomResultDto>(
            "RecoverHostToken",
            RoomCode!,
            cancellationToken);
        HostToken = creds.HostToken;

        // Send ResumePlayback/SyncPlaybackTime cleanly in case the room auto-paused during downtime.
        try
        {
            await _connection.InvokeAsync("ResumePlayback", RoomCode!, HostToken, roundId, 12000, cancellationToken);
        }
        catch
        {
            await _connection.InvokeAsync("SyncPlaybackTime", RoomCode!, HostToken, roundId, 12000, cancellationToken);
        }
    }

    public async Task RunHeartbeatLoopAsync(Guid roundId, CancellationToken roundStopToken)
    {
        int elapsedMs = 2000;
        while (!roundStopToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(2000, roundStopToken);
                if (_connection is { State: HubConnectionState.Connected } && !string.IsNullOrEmpty(RoomCode) && !string.IsNullOrEmpty(HostToken))
                {
                    await _connection.InvokeAsync("SyncPlaybackTime", RoomCode, HostToken, roundId, elapsedMs, roundStopToken);
                    elapsedMs += 2000;
                }
            }
            catch (OperationCanceledException) when (roundStopToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Ignore transient errors while server is intentionally crashed or closing.
            }
        }
    }

    private HubConnection BuildConnection(string hubUrl)
    {
        HubConnection conn = new HubConnectionBuilder()
            .WithUrl(hubUrl, http =>
            {
                http.Transports = HttpTransportType.WebSockets;
                http.SkipNegotiation = true;
                http.Headers["Origin"] = _origin;
                http.Headers["Cookie"] = $"{AuthConstants.CookieName}={_hostCookieValue}";
            })
            .Build();

        conn.On<Guid, string, string, int, int>("LoadTrack", (roundId, _, uri, startOffset, duration) =>
        {
            lock (_tcsLock)
            {
                _loadTrackTcs?.TrySetResult((roundId, uri, startOffset, duration));
            }
        });

        conn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, _, _, titleMask, artistMask, _) =>
        {
            lock (_tcsLock)
            {
                _roundStartedTcs?.TrySetResult((roundId, titleMask, artistMask));
            }
        });

        if (_samplePayloads)
        {
            conn.On<Guid, IReadOnlyList<CharRevealDto>>("RevealCharacters", (roundId, reveals) =>
            {
                int bytes = JsonSerializer.SerializeToUtf8Bytes(new { roundId, reveals }).Length;
                _metrics.RecordRevealPayloadBytes(bytes);
            });

            conn.On<int, IReadOnlyList<PlayerSummaryDto>>("RoomRosterUpdated", (activeCount, topPlayers) =>
            {
                int bytes = JsonSerializer.SerializeToUtf8Bytes(new { activeCount, topPlayers }).Length;
                _metrics.RecordStageSummaryOrRosterPayloadBytes(bytes);
            });
        }

        conn.On<SummaryDetailsDto>("StageSummaryUpdated", summary =>
        {
            if (_samplePayloads)
            {
                int bytes = JsonSerializer.SerializeToUtf8Bytes(summary).Length;
                _metrics.RecordStageSummaryOrRosterPayloadBytes(bytes);
            }

            lock (_tcsLock)
            {
                _stageSummaryTcs?.TrySetResult(summary.RoundId);
            }
        });

        return conn;
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch
            {
                // Ignore teardown race.
            }
        }
    }
}

public static class SignalRSwarmRunner
{
    private const int HandshakeConcurrencyLimit = 128;

    public static async Task<SwarmRunOutcome> RunFullGameAsync(
        LoadTestOptions options,
        string hostCookie,
        int rooms,
        int playersPerRoom,
        int rounds,
        LoadMetricsCollector metrics,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        string hubUrl = $"{options.TargetUrl}/hubs/game";
        List<SimulatedHostClient> hosts = new(rooms);
        List<SimulatedPlayerClient> players = new(rooms * playersPerRoom);
        int? dbBefore = await QueryActiveDbConnectionsAsync(options.DbConnectionString, cancellationToken);
        int? dbPeak = dbBefore;

        try
        {
            // 1. Connect all Hosts and create rooms concurrently
            for (int r = 0; r < rooms; r++)
            {
                hosts.Add(new SimulatedHostClient(
                    options.Origin,
                    hostCookie,
                    $"LoadHost-{r + 1:D2}",
                    metrics,
                    options.ConnectTimeoutMs,
                    options.OperationTimeoutMs,
                    samplePayloads: true));
            }

            await ParallelForEachLimitedAsync(
                hosts,
                Math.Min(HandshakeConcurrencyLimit, Math.Max(8, rooms)),
                (host, ct) => host.ConnectAndCreateRoomAsync(hubUrl, Math.Max(5, rounds), ct),
                cancellationToken);

            // 2. Connect all Players concurrently and hold all WebSockets open simultaneously
            foreach (SimulatedHostClient host in hosts)
            {
                string code = host.RoomCode ?? throw new InvalidOperationException("Missing created RoomCode.");
                IReadOnlyList<string> roomPlayerNames = GuestUsernameGenerator.GenerateUniqueRoomCandidates(playersPerRoom);
                for (int p = 0; p < playersPerRoom; p++)
                {
                    players.Add(new SimulatedPlayerClient(
                        options.Origin,
                        code,
                        roomPlayerNames[p],
                        metrics,
                        options.ConnectTimeoutMs,
                        options.OperationTimeoutMs));
                }
            }

            await ParallelForEachLimitedAsync(
                players,
                HandshakeConcurrencyLimit,
                (player, ct) => player.ConnectAndJoinAsync(hubUrl, ct),
                cancellationToken);

            double? crashRecoveryMs = null;
            bool? crashRecoveryPassed = null;

            for (int roundIdx = 1; roundIdx <= rounds; roundIdx++)
            {
                ConcurrentDictionary<string, (Guid RoundId, ResolvedDemoAnswer Answer)> roundMetaByRoom = new(StringComparer.Ordinal);

                await ParallelForEachLimitedAsync(
                    hosts,
                    Math.Min(HandshakeConcurrencyLimit, Math.Max(8, rooms)),
                    async (host, ct) =>
                    {
                        (Guid roundId, ResolvedDemoAnswer answer) = await host.StartAndConfirmRoundAsync(ct);
                        roundMetaByRoom[host.RoomCode!] = (roundId, answer);
                    },
                    cancellationToken);

                using CancellationTokenSource roundHeartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task[] heartbeatTasks = hosts
                    .Select(h => h.RunHeartbeatLoopAsync(roundMetaByRoom[h.RoomCode!].RoundId, roundHeartbeatCts.Token))
                    .ToArray();

                // Wave A: Simultaneous Wrong Guesses
                if (options.WrongGuessPercent > 0)
                {
                    int wrongEveryNth = Math.Max(1, (int)Math.Round(100.0 / options.WrongGuessPercent));
                    List<SimulatedPlayerClient> wrongWave = players
                        .Where((_, idx) => idx % wrongEveryNth == 0)
                        .ToList();

                    await ExecuteStaggeredBurstAsync(
                        wrongWave,
                        options.GuessBurstWindowMs,
                        (player, ct) =>
                        {
                            Guid rid = roundMetaByRoom[player.RoomCode].RoundId;
                            return player.SubmitGuessAsync(rid, "Definitely Wrong Guess", expectAccepted: false, ct);
                        },
                        cancellationToken);

                    await Task.Delay(1150, cancellationToken);
                }

                // Wave B: Simultaneous Artist Solve Burst
                await ExecuteStaggeredBurstAsync(
                    players,
                    options.GuessBurstWindowMs,
                    (player, ct) =>
                    {
                        (Guid rid, ResolvedDemoAnswer ans) = roundMetaByRoom[player.RoomCode];
                        return player.SubmitGuessAsync(rid, ans.ArtistName, expectAccepted: true, ct);
                    },
                    cancellationToken);

                // Wave B2: Concurrent #68 Public Room Chat Burst (25% of players per room)
                List<SimulatedPlayerClient> chatWave = players.Where((_, idx) => idx % 4 == 0).ToList();
                await ExecuteStaggeredBurstAsync(
                    chatWave,
                    options.GuessBurstWindowMs,
                    (player, ct) => player.SendPublicChatAsync($"Load test chat cheer from {player.DisplayName}!", ct),
                    cancellationToken);

                int? peakDuringBurst = await QueryActiveDbConnectionsAsync(options.DbConnectionString, cancellationToken);
                if (peakDuringBurst.HasValue)
                {
                    dbPeak = Math.Max(dbPeak ?? 0, peakDuringBurst.Value);
                }

                // Optional Crash & Restart Recovery test mid-Round 1
                if (roundIdx == 1 && !string.IsNullOrWhiteSpace(options.CrashContainerName))
                {
                    await roundHeartbeatCts.CancelAsync();
                    try
                    {
                        await Task.WhenAll(heartbeatTasks);
                    }
                    catch
                    {
                        // Cancelled cleanly.
                    }

                    string[] codes = hosts.Select(h => h.RoomCode!).ToArray();
                    (double recMs, bool recOk) = await CrashRecoveryRunner.KillAndRestartContainerAndVerifyAsync(
                        options.CrashContainerName,
                        options.TargetUrl,
                        options.DbConnectionString,
                        codes,
                        httpClient,
                        cancellationToken);

                    crashRecoveryMs = recMs;
                    crashRecoveryPassed = recOk;

                    await ParallelForEachLimitedAsync(
                        hosts,
                        Math.Min(HandshakeConcurrencyLimit, Math.Max(8, rooms)),
                        (host, ct) => host.ReconnectAndRecoverAfterCrashAsync(hubUrl, roundMetaByRoom[host.RoomCode!].RoundId, ct),
                        cancellationToken);

                    await ParallelForEachLimitedAsync(
                        players,
                        HandshakeConcurrencyLimit,
                        (player, ct) => player.ReconnectAndSyncAsync(hubUrl, ct),
                        cancellationToken);
                }
                else if (options.ReconnectStormPercent > 0)
                {
                    // Reconnect storm without crash
                    int reconEveryNth = Math.Max(1, (int)Math.Round(100.0 / options.ReconnectStormPercent));
                    List<SimulatedPlayerClient> reconWave = players
                        .Where((_, idx) => idx % reconEveryNth == 0)
                        .ToList();

                    await ParallelForEachLimitedAsync(
                        reconWave,
                        HandshakeConcurrencyLimit,
                        (player, ct) => player.ReconnectAndSyncAsync(hubUrl, ct),
                        cancellationToken);
                }

                // Wave C: Simultaneous Title Solve Burst (completes round early for all rooms)
                await ExecuteStaggeredBurstAsync(
                    players,
                    options.GuessBurstWindowMs,
                    (player, ct) =>
                    {
                        (Guid rid, ResolvedDemoAnswer ans) = roundMetaByRoom[player.RoomCode];
                        return player.SubmitGuessAsync(rid, ans.CleanTitle, expectAccepted: true, ct);
                    },
                    cancellationToken);

                // Wait for StageSummaryUpdated fan-out before advancing or finishing
                using (CancellationTokenSource roundEndWaitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    roundEndWaitCts.CancelAfter(Math.Max(options.OperationTimeoutMs, 10000));
                    try
                    {
                        await Task.WhenAll(hosts.Select(h => h.WaitForStageSummaryUpdatedAsync(roundEndWaitCts.Token)));
                    }
                    catch
                    {
                        // Timeout already reflects in Guess metrics if any room lagged.
                    }
                }

                await roundHeartbeatCts.CancelAsync();
                try
                {
                    await Task.WhenAll(heartbeatTasks);
                }
                catch
                {
                    // Heartbeat loop stopped.
                }
            }

            long expectedSolves = players.Sum(p => p.SuccessfulSolveEvents);
            long? persistedSolves = null;
            bool? scoreParityPassed = null;

            if (!string.IsNullOrWhiteSpace(options.DbConnectionString))
            {
                // Allow RoundPersistenceHostedService 500ms batch timer to flush tail batch.
                await Task.Delay(1200, cancellationToken);
                string[] createdCodes = hosts.Select(h => h.RoomCode!).ToArray();
                long expectedTotalPoints = players.Sum(p => p.ExpectedTotalScore);
                (persistedSolves, scoreParityPassed) = await VerifyDatabaseSolvesAsync(
                    options.DbConnectionString,
                    createdCodes,
                    expectedSolves,
                    expectedTotalPoints,
                    cancellationToken);
            }

            int? dbAfter = await QueryActiveDbConnectionsAsync(options.DbConnectionString, cancellationToken);
            return new SwarmRunOutcome(
                expectedSolves,
                dbBefore,
                dbPeak,
                dbAfter,
                persistedSolves,
                scoreParityPassed,
                crashRecoveryMs,
                crashRecoveryPassed);
        }
        finally
        {
            await DisposeAllAsync(players);
            await DisposeAllAsync(hosts);
        }
    }

    public static async Task RunJoinExistingRoomsAsync(
        LoadTestOptions options,
        LoadMetricsCollector metrics,
        CancellationToken cancellationToken)
    {
        string hubUrl = $"{options.TargetUrl}/hubs/game";
        List<SimulatedPlayerClient> players = new(options.RoomCodes.Count * options.PlayersPerRoom);

        try
        {
            foreach (string code in options.RoomCodes)
            {
                IReadOnlyList<string> roomPlayerNames =
                    GuestUsernameGenerator.GenerateUniqueRoomCandidates(options.PlayersPerRoom, forceNumericTag: true);
                for (int p = 0; p < options.PlayersPerRoom; p++)
                {
                    players.Add(new SimulatedPlayerClient(
                        options.Origin,
                        code,
                        roomPlayerNames[p],
                        metrics,
                        options.ConnectTimeoutMs,
                        options.OperationTimeoutMs));
                }
            }

            await ParallelForEachLimitedAsync(
                players,
                HandshakeConcurrencyLimit,
                (player, ct) => player.ConnectAndJoinAsync(hubUrl, ct),
                cancellationToken);

            // Burst waves on active rounds in those browser-hosted rooms:
            ResolvedDemoAnswer? TryResolve(SimulatedPlayerClient p) =>
                DemoTrackMaskResolver.TryResolveFromMasks(p.CurrentTitleMask, p.CurrentArtistMask);

            await ExecuteStaggeredBurstAsync(
                players,
                options.GuessBurstWindowMs,
                async (player, ct) =>
                {
                    if (player.CurrentRoundId is not { } rid)
                    {
                        return;
                    }

                    ResolvedDemoAnswer? answer = TryResolve(player);
                    if (answer is not null)
                    {
                        await player.SubmitGuessAsync(rid, answer.ArtistName, expectAccepted: true, ct);
                        await player.SubmitGuessAsync(rid, answer.CleanTitle, expectAccepted: true, ct);
                    }
                    else
                    {
                        await player.SubmitGuessAsync(rid, "LoadTest Probe Guess", expectAccepted: false, ct);
                    }
                },
                cancellationToken);
        }
        finally
        {
            await DisposeAllAsync(players);
        }
    }

    public static async Task RunPublicBurstAsync(
        LoadTestOptions options,
        LoadMetricsCollector metrics,
        CancellationToken cancellationToken)
    {
        string hubUrl = $"{options.TargetUrl}/hubs/game";
        OperationMetricRecorder wsConnectRec = metrics.GetOrCreate("SignalR:PublicWsConnect");
        OperationMetricRecorder authzGuardRec = metrics.GetOrCreate("SignalR:AuthZGuardBurst");
        OperationMetricRecorder joinRejectRec = metrics.GetOrCreate("SignalR:MissingRoomJoinBurst");

        ConcurrentBag<HubConnection> connections = [];
        try
        {
            int[] indices = Enumerable.Range(0, options.PublicWsConnections).ToArray();
            await ParallelForEachLimitedAsync(
                indices,
                HandshakeConcurrencyLimit,
                async (_, ct) =>
                {
                    long startTs = Stopwatch.GetTimestamp();
                    try
                    {
                        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(options.ConnectTimeoutMs);

                        HubConnection conn = new HubConnectionBuilder()
                            .WithUrl(hubUrl, http =>
                            {
                                http.Transports = HttpTransportType.WebSockets;
                                http.SkipNegotiation = true;
                                http.Headers["Origin"] = options.Origin;
                            })
                            .Build();

                        await conn.StartAsync(cts.Token);
                        connections.Add(conn);
                        long endTs = Stopwatch.GetTimestamp();
                        wsConnectRec.RecordSuccess(Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds, startTs, endTs);
                    }
                    catch (Exception ex)
                    {
                        long endTs = Stopwatch.GetTimestamp();
                        wsConnectRec.RecordFailure(
                            LoadMetricsCollector.ClassifyException(ex),
                            LoadMetricsCollector.IsTimeoutException(ex),
                            Stopwatch.GetElapsedTime(startTs, endTs).TotalMilliseconds,
                            startTs,
                            endTs);
                    }
                },
                cancellationToken);

            List<HubConnection> active = [.. connections];
            await ExecuteStaggeredBurstAsync(
                active,
                options.GuessBurstWindowMs,
                async (conn, ct) =>
                {
                    // 1. Verify [Authorize] enforcement latency under burst load
                    long authStart = Stopwatch.GetTimestamp();
                    try
                    {
                        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(options.OperationTimeoutMs);
                        await conn.InvokeAsync("CreateGameRoom", "UnauthStorm", 5, 1, "local", null, null, 0, (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null, cts.Token);
                        authzGuardRec.RecordFailure("UnexpectedAllow", isTimeout: false, Stopwatch.GetElapsedTime(authStart).TotalMilliseconds, authStart, Stopwatch.GetTimestamp());
                    }
                    catch (Exception ex) when (ex.Message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
                    {
                        long endTs = Stopwatch.GetTimestamp();
                        authzGuardRec.RecordSuccess(Stopwatch.GetElapsedTime(authStart, endTs).TotalMilliseconds, authStart, endTs);
                    }
                    catch (Exception ex)
                    {
                        long endTs = Stopwatch.GetTimestamp();
                        authzGuardRec.RecordFailure(LoadMetricsCollector.ClassifyException(ex), LoadMetricsCollector.IsTimeoutException(ex), Stopwatch.GetElapsedTime(authStart, endTs).TotalMilliseconds, authStart, endTs);
                    }

                    // 2. Verify anonymous Hub invocation routing/lookup latency under burst load
                    long joinStart = Stopwatch.GetTimestamp();
                    try
                    {
                        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(options.OperationTimeoutMs);
                        await conn.InvokeAsync("JoinRoomAsPlayer", "ZZZZ99", Guid.NewGuid().ToString("D"), "StormProbe", cts.Token);
                        joinRejectRec.RecordFailure("UnexpectedSuccess", isTimeout: false, Stopwatch.GetElapsedTime(joinStart).TotalMilliseconds, joinStart, Stopwatch.GetTimestamp());
                    }
                    catch (Exception ex) when (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
                    {
                        long endTs = Stopwatch.GetTimestamp();
                        joinRejectRec.RecordSuccess(Stopwatch.GetElapsedTime(joinStart, endTs).TotalMilliseconds, joinStart, endTs);
                    }
                    catch (Exception ex)
                    {
                        long endTs = Stopwatch.GetTimestamp();
                        joinRejectRec.RecordFailure(LoadMetricsCollector.ClassifyException(ex), LoadMetricsCollector.IsTimeoutException(ex), Stopwatch.GetElapsedTime(joinStart, endTs).TotalMilliseconds, joinStart, endTs);
                    }
                },
                cancellationToken);
        }
        finally
        {
            await DisposeAllAsync(connections);
        }
    }

    private static async Task ExecuteStaggeredBurstAsync<T>(
        IReadOnlyList<T> items,
        int windowMs,
        Func<T, CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (windowMs <= 0)
        {
            TaskCompletionSource startBarrier = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task[] simultaneous = new Task[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                T item = items[i];
                simultaneous[i] = Task.Run(async () =>
                {
                    await startBarrier.Task.WaitAsync(cancellationToken);
                    await work(item, cancellationToken);
                }, cancellationToken);
            }

            // Release all N clients simultaneously once tasks are scheduled.
            await Task.Delay(25, cancellationToken);
            startBarrier.TrySetResult();
            await Task.WhenAll(simultaneous);
            return;
        }

        Task[] tasks = new Task[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            T item = items[i];
            int delayMs = (int)((long)i * windowMs / Math.Max(1, items.Count));
            tasks[i] = Task.Run(async () =>
            {
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, cancellationToken);
                }

                await work(item, cancellationToken);
            }, cancellationToken);
        }

        await Task.WhenAll(tasks);
    }

    private static async Task ParallelForEachLimitedAsync<T>(
        IEnumerable<T> items,
        int maxConcurrency,
        Func<T, CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        using SemaphoreSlim gate = new(maxConcurrency, maxConcurrency);
        List<Task> tasks = [];
        foreach (T item in items)
        {
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    await work(item, cancellationToken);
                }
                finally
                {
                    gate.Release();
                }
            }, cancellationToken));
        }

        await Task.WhenAll(tasks);
    }

    private static async Task<int?> QueryActiveDbConnectionsAsync(string? dbConn, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dbConn))
        {
            return null;
        }

        try
        {
            NpgsqlConnectionStringBuilder csBuilder = new(dbConn) { MaxPoolSize = 2 };
            await using NpgsqlDataSource ds = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
            await using NpgsqlConnection conn = await ds.OpenConnectionAsync(cancellationToken);
            return await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*)::int FROM pg_stat_activity WHERE datname = current_database();",
                    cancellationToken: cancellationToken));
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(long PersistedSolves, bool ScoreParityPassed)> VerifyDatabaseSolvesAsync(
        string dbConn,
        string[] roomCodes,
        long expectedSolves,
        long expectedTotalPoints,
        CancellationToken cancellationToken)
    {
        NpgsqlConnectionStringBuilder csBuilder = new(dbConn) { MaxPoolSize = 2 };
        await using NpgsqlDataSource ds = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
        await using NpgsqlConnection conn = await ds.OpenConnectionAsync(cancellationToken);

        long persisted = await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(
                "SELECT COUNT(*)::bigint FROM round_results WHERE room_code = ANY(@Codes);",
                new { Codes = roomCodes },
                cancellationToken: cancellationToken));

        long resultPoints = await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(
                "SELECT COALESCE(SUM(points_awarded), 0)::bigint FROM round_results WHERE room_code = ANY(@Codes);",
                new { Codes = roomCodes },
                cancellationToken: cancellationToken));

        long playerTablePoints = await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(
                "SELECT COALESCE(SUM(total_score), 0)::bigint FROM room_players WHERE room_code = ANY(@Codes);",
                new { Codes = roomCodes },
                cancellationToken: cancellationToken));

        bool parity = persisted == expectedSolves &&
                      resultPoints == expectedTotalPoints &&
                      playerTablePoints == expectedTotalPoints;

        return (persisted, parity);
    }

    private static async Task DisposeAllAsync<T>(IEnumerable<T> disposables) where T : IAsyncDisposable
    {
        try
        {
            await Task.WhenAll(disposables.Select(async item =>
            {
                try
                {
                    await item.DisposeAsync();
                }
                catch
                {
                    // Ignore dispose errors cleanly.
                }
            })).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            // Bound teardown time if connections dropped during container crash tests.
        }
    }
}
