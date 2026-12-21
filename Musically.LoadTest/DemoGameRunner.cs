using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Auth;
using Musically.API.Contracts;

namespace Musically.LoadTest;

public enum DemoBotTier
{
    Fast,
    Balanced,
    Casual
}

public sealed record DemoGuessStep(TimeSpan Delay, string GuessText, bool IsProbe);

public sealed record DemoBotProfile(
    int Index,
    string DisplayName,
    DemoBotTier Tier,
    bool ArtistFirst,
    bool SolvesBoth);

public static class DemoBotScheduleBuilder
{
    private static readonly string[] ProbeGuesses =
    [
        "midnight echoes",
        "neon skyline",
        "golden hour",
        "silver static",
        "velvet radio",
        "sunday drive",
        "paper moon",
        "electric tide"
    ];

    /// <summary>
    /// Builds deterministic bot personas distributed across Fast, Balanced, and Casual skill tiers,
    /// using <see cref="GuestUsernameGenerator"/> for unique music-themed usernames.
    /// </summary>
    public static IReadOnlyList<DemoBotProfile> BuildProfiles(int botCount)
    {
        int count = Math.Clamp(botCount, 1, 50);
        IReadOnlyList<string> generatedNames = GuestUsernameGenerator.GenerateUniqueRoomCandidates(count);
        List<DemoBotProfile> profiles = new(count);

        for (int i = 0; i < count; i++)
        {
            string name = generatedNames[i];
            DemoBotTier tier = (i % 4) switch
            {
                0 => DemoBotTier.Fast,
                3 => DemoBotTier.Casual,
                _ => DemoBotTier.Balanced
            };

            // Keep some casual bots on single-target solves so 60s rounds don't end prematurely.
            bool solvesBoth = tier != DemoBotTier.Casual || (i % 8 != 7);
            bool artistFirst = (i % 2) == 0;

            profiles.Add(new DemoBotProfile(i, name, tier, artistFirst, solvesBoth));
        }

        return profiles;
    }

    /// <summary>
    /// Builds a staggered guess schedule for one bot across a round so leaderboard rank updates feel organic.
    /// </summary>
    public static IReadOnlyList<DemoGuessStep> BuildRoundSchedule(
        DemoBotProfile profile,
        ResolvedDemoAnswer? knownAnswer,
        int roundNumber,
        int roundDurationMs = 60000,
        int alreadyElapsedMs = 0)
    {
        int safeCeilingMs = Math.Max(6500, roundDurationMs - 2500);
        Random rng = new(HashCode.Combine(roundNumber, profile.Index, 4242));
        List<DemoGuessStep> steps = [];

        if (knownAnswer is null)
        {
            // Non-demo playlists (e.g. Spotify) stay unspoiled: bots send 1-2 harmless probes for crowd feel.
            int probeCount = profile.Tier == DemoBotTier.Casual ? 1 : 2;
            int minOffset = Math.Max(4500, alreadyElapsedMs + 2000);
            for (int p = 0; p < probeCount && minOffset < safeCeilingMs; p++)
            {
                int delayMs = rng.Next(minOffset, Math.Min(safeCeilingMs, minOffset + 14000));
                string probe = ProbeGuesses[(profile.Index + roundNumber + p) % ProbeGuesses.Length];
                steps.Add(new DemoGuessStep(TimeSpan.FromMilliseconds(delayMs), probe, IsProbe: true));
                minOffset = delayMs + 5000;
            }

            return steps;
        }

        (int minFirstMs, int maxFirstMs, int minGapMs, int maxGapMs, int probeChancePct) = profile.Tier switch
        {
            DemoBotTier.Fast => (7500, 13500, 5500, 10500, 20),
            DemoBotTier.Balanced => (14000, 28000, 8000, 16000, 55),
            _ => (34000, 47000, 7000, 12000, 50)
        };

        int firstFloor = Math.Max(minFirstMs, alreadyElapsedMs + 2500);
        if (firstFloor >= safeCeilingMs)
        {
            return steps;
        }

        int firstDelayMs = rng.Next(firstFloor, Math.Max(firstFloor + 1, Math.Min(maxFirstMs, safeCeilingMs)));

        if (rng.Next(100) < probeChancePct)
        {
            int probeMin = Math.Max(4500, alreadyElapsedMs + 1500);
            int probeMax = Math.Max(probeMin + 1, firstDelayMs - 2500);
            if (probeMax > probeMin)
            {
                int probeDelayMs = rng.Next(probeMin, probeMax);
                string probe = ProbeGuesses[(profile.Index + roundNumber) % ProbeGuesses.Length];
                steps.Add(new DemoGuessStep(TimeSpan.FromMilliseconds(probeDelayMs), probe, IsProbe: true));
            }
        }

        bool artistFirstThisRound = ((roundNumber + (profile.ArtistFirst ? 0 : 1)) % 2) == 0;
        string firstAnswer = artistFirstThisRound ? knownAnswer.ArtistName : knownAnswer.CleanTitle;
        string secondAnswer = artistFirstThisRound ? knownAnswer.CleanTitle : knownAnswer.ArtistName;

        steps.Add(new DemoGuessStep(TimeSpan.FromMilliseconds(firstDelayMs), firstAnswer, IsProbe: false));

        if (profile.SolvesBoth)
        {
            int gapMs = rng.Next(minGapMs, maxGapMs + 1);
            int secondDelayMs = Math.Min(safeCeilingMs, firstDelayMs + gapMs);
            if (secondDelayMs >= firstDelayMs + 2500)
            {
                steps.Add(new DemoGuessStep(TimeSpan.FromMilliseconds(secondDelayMs), secondAnswer, IsProbe: false));
            }
        }

        steps.Sort(static (a, b) => a.Delay.CompareTo(b.Delay));
        return steps;
    }
}

internal sealed class DemoBotClient : IAsyncDisposable
{
    private readonly string _roomCode;
    private readonly DemoBotProfile _profile;
    private readonly bool _logActivity;
    private HubConnection? _connection;
    private volatile bool _isKicked;
    private Guid? _publicPlayerId;
    private volatile bool _allowPlayerPass;
    private volatile bool _isThemeRoundOpen;
    private int _lastThemeGuessRound;
    private MatchEventSettingsDto? _lastMatchSettings;

    private static readonly string[] SampleThemeGuesses =
    [
        "90s Throwbacks",
        "Movie Soundtracks",
        "One-Hit Wonders",
        "Road Trip Anthems",
        "Colors in the Title",
        "Animals in the Band Name",
        "Breakup Songs",
        "Summer Hits",
        "Demo Pack Classics",
        "Songs with Numbers",
    ];

    public string PlayerSessionId { get; } = Guid.NewGuid().ToString("D").ToLowerInvariant();
    public string DisplayName => _profile.DisplayName;
    public DemoBotProfile Profile => _profile;
    public MatchEventSettingsDto? LastMatchSettings => _lastMatchSettings;
    public bool AllowPlayerPass => _allowPlayerPass;

    public event Action<RoomSyncSnapshotDto>? OnFullStateSync;
    public event Action<Guid, int, string, string, int>? OnRoundStarted;
    public event Action<Guid, string, string, IReadOnlyList<PlayerSummaryDto>>? OnStageSummaryUpdated;
    public event Action<int, IReadOnlyList<PlayerSummaryDto>>? OnGameEnded;

    public DemoBotClient(string roomCode, DemoBotProfile profile, bool logActivity)
    {
        _roomCode = roomCode;
        _profile = profile;
        _logActivity = logActivity;
    }

    public async Task ConnectAndJoinAsync(string hubUrl, string origin, int timeoutMs, CancellationToken cancellationToken)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeoutMs);

        HubConnection conn = DemoGameRunner.BuildHubConnection(hubUrl, origin, hostCookie: null);
        TaskCompletionSource<bool> syncedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        conn.On<RoomSyncSnapshotDto>("FullStateSync", snap =>
        {
            _lastMatchSettings = snap.MatchSettings;
            _allowPlayerPass = snap.RoomOptions?.Pacing.AllowPlayerPass ?? false;
            _isThemeRoundOpen = snap.RoundTheme is { IsThemeRound: true, GuessesOpen: true };
            if (_isThemeRoundOpen && snap.RoundTheme is not null)
            {
                MaybeScheduleThemeGuess(snap.RoundTheme.GameRoundNumber, cancellationToken);
            }
            if (snap.CallerRaffleTickets is { Count: > 0 } tickets)
            {
                _publicPlayerId ??= tickets[0].PlayerId;
            }
            syncedTcs.TrySetResult(true);
            OnFullStateSync?.Invoke(snap);
        });
        conn.On<MatchEventSettingsDto>("MatchSettingsUpdated", settings =>
        {
            _lastMatchSettings = settings;
        });
        conn.On<RoomOptionsDto>("RoomOptionsUpdated", options =>
        {
            _allowPlayerPass = options.Pacing.AllowPlayerPass;
        });
        conn.On<RoundThemeStateDto?>("RoundThemeUpdated", theme =>
        {
            _isThemeRoundOpen = theme is { IsThemeRound: true, GuessesOpen: true };
            if (_isThemeRoundOpen && theme is not null)
            {
                MaybeScheduleThemeGuess(theme.GameRoundNumber, cancellationToken);
            }
        });
        conn.On<RaffleTicketAwardNotificationDto>("RaffleTicketsAwarded", award =>
        {
            if (award.Tickets.Count > 0)
            {
                _publicPlayerId ??= award.Tickets[0].PlayerId;
                if (_logActivity)
                {
                    Console.WriteLine($"  [T] {_profile.DisplayName,-14} earned raffle tickets: {award.SummaryMessage}");
                }
            }
        });
        conn.On<RaffleDrawPublicDto?>("RaffleDrawUpdated", draw =>
        {
            if (draw is null ||
                draw.Status != RaffleDrawStatus.PendingClaim ||
                !draw.WinningTicketNumber.HasValue ||
                !_publicPlayerId.HasValue ||
                draw.WinnerPlayerId != _publicPlayerId.Value)
            {
                return;
            }

            int winningTicket = draw.WinningTicketNumber.Value;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(1500), cancellationToken);
                    if (_connection is not null && !_isKicked)
                    {
                        await _connection.InvokeAsync("ClaimRaffleTicket", _roomCode, PlayerSessionId, winningTicket, cancellationToken);
                        if (_logActivity)
                        {
                            Console.WriteLine($"  [★] {_profile.DisplayName,-14} claimed winning raffle ticket #{winningTicket}!");
                        }
                    }
                }
                catch
                {
                    // Ignore cancellation or host void races.
                }
            }, cancellationToken);
        });
        conn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, roundNum, _, titleMask, artistMask, durationMs) =>
            OnRoundStarted?.Invoke(roundId, roundNum, titleMask, artistMask, durationMs));
        conn.On<SummaryDetailsDto>("StageSummaryUpdated", summary =>
            OnStageSummaryUpdated?.Invoke(summary.RoundId, summary.SongTitle, summary.SongArtist, summary.PrimaryTop));
        conn.On<int, IReadOnlyList<PlayerSummaryDto>>("GameEnded", (totalRounds, finalLeaderboard) =>
            OnGameEnded?.Invoke(totalRounds, finalLeaderboard));
        conn.On<Guid, string, int, int, int, bool>("GuessAccepted", (_, target, points, total, rank, _) =>
        {
            if (_logActivity)
            {
                Console.WriteLine($"  [+] {_profile.DisplayName,-14} solved {target,-6} (+{points,3} pts, total={total,4}, rank=#{rank})");
            }
        });
        conn.On<string, string>("KickedFromRoom", (_, reason) =>
        {
            _isKicked = true;
            if (_logActivity)
            {
                Console.WriteLine($"  [x] {_profile.DisplayName,-14} removed from room ({reason})");
            }
        });

        await conn.StartAsync(cts.Token);
        await conn.InvokeAsync("JoinRoomAsPlayer", _roomCode, PlayerSessionId, _profile.DisplayName, cts.Token);
        await syncedTcs.Task.WaitAsync(cts.Token);
        _connection = conn;
    }

    private void MaybeScheduleThemeGuess(int gameRoundNumber, CancellationToken cancellationToken)
    {
        if (gameRoundNumber <= 0 || _lastThemeGuessRound == gameRoundNumber || _isKicked)
        {
            return;
        }

        // Roughly 60% of bots submit a theme guess so Host gets a lively FIFO list.
        if ((_profile.DisplayName.GetHashCode(StringComparison.Ordinal) & 0x7FFF) % 10 >= 6)
        {
            return;
        }

        _lastThemeGuessRound = gameRoundNumber;
        _ = Task.Run(async () =>
        {
            try
            {
                int delayMs = Random.Shared.Next(1000, 6000);
                await Task.Delay(delayMs, cancellationToken);
                if (_connection is null || _isKicked || !_isThemeRoundOpen)
                {
                    return;
                }

                string guess = SampleThemeGuesses[Random.Shared.Next(SampleThemeGuesses.Length)];
                await _connection.InvokeAsync<ThemeGuessDto>(
                    "SubmitThemeGuess",
                    _roomCode,
                    PlayerSessionId,
                    guess,
                    cancellationToken);
                if (_logActivity)
                {
                    Console.WriteLine($"  [?] {_profile.DisplayName,-14} guessed theme: \"{guess}\"");
                }
            }
            catch
            {
                // Ignore if host already closed guesses or player already guessed this song.
            }
        }, cancellationToken);
    }

    public async Task<RoomTeamDto?> CreateTeamAsync(string teamName, CancellationToken cancellationToken)
    {
        if (_connection is null || _isKicked)
        {
            return null;
        }

        try
        {
            RoomTeamDto created = await _connection.InvokeAsync<RoomTeamDto>(
                "CreateTeam",
                _roomCode,
                PlayerSessionId,
                teamName,
                cancellationToken);
            if (_logActivity)
            {
                Console.WriteLine($"  [TEAM] {_profile.DisplayName,-14} created team \"{created.Name}\" (code: {created.TeamCode})");
            }
            return created;
        }
        catch (Exception ex)
        {
            if (_logActivity)
            {
                Console.WriteLine($"  [!] {_profile.DisplayName} create team error: {ex.Message}");
            }
            return null;
        }
    }

    public async Task<bool> JoinTeamAsync(string teamCode, CancellationToken cancellationToken)
    {
        if (_connection is null || _isKicked)
        {
            return false;
        }

        try
        {
            await _connection.InvokeAsync<RoomTeamDto>(
                "JoinTeam",
                _roomCode,
                PlayerSessionId,
                teamCode,
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            if (_logActivity)
            {
                Console.WriteLine($"  [!] {_profile.DisplayName} join team error: {ex.Message}");
            }
            return false;
        }
    }

    public async Task TryPassSongAsync(Guid roundId, CancellationToken cancellationToken)
    {
        if (_connection is null || _isKicked)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            await _connection.InvokeAsync<bool>("PassCurrentSong", _roomCode, PlayerSessionId, roundId, cancellationToken);
            if (_logActivity)
            {
                Console.WriteLine($"  [~] {_profile.DisplayName,-14} passed on current song");
            }
        }
        catch
        {
            // Ignore pass errors when AllowPlayerPass is disabled or song ended.
        }
    }

    public async Task ExecuteRoundScheduleAsync(
        Guid roundId,
        IReadOnlyList<DemoGuessStep> schedule,
        CancellationToken roundCancellationToken)
    {
        if (_connection is null || _isKicked || schedule.Count == 0)
        {
            return;
        }

        TimeSpan elapsed = TimeSpan.Zero;
        foreach (DemoGuessStep step in schedule)
        {
            if (_isKicked)
            {
                return;
            }
            TimeSpan wait = step.Delay - elapsed;
            if (wait > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(wait, roundCancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            elapsed = step.Delay;
            if (roundCancellationToken.IsCancellationRequested || _isKicked)
            {
                return;
            }

            try
            {
                await _connection.InvokeAsync(
                    "SubmitGuess",
                    _roomCode,
                    PlayerSessionId,
                    roundId,
                    step.GuessText,
                    roundCancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_logActivity)
                {
                    Console.WriteLine($"  [!] {_profile.DisplayName} guess error: {ex.Message}");
                }
            }
        }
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
                // Ignore connection teardown races.
            }
        }
    }
}

public static class DemoGameRunner
{
    public static string? BuildStageUrl(string targetUrl, string roomCode, string? displayToken)
    {
        if (string.IsNullOrWhiteSpace(targetUrl) ||
            string.IsNullOrWhiteSpace(roomCode) ||
            string.IsNullOrWhiteSpace(displayToken))
        {
            return null;
        }

        string baseUrl = targetUrl.Trim().TrimEnd('/');
        string normalizedRoom = roomCode.Trim().ToUpperInvariant();
        return $"{baseUrl}/stage/{normalizedRoom}?dt={Uri.EscapeDataString(displayToken.Trim())}";
    }

    public static async Task<int> RunAsync(LoadTestOptions options, CancellationToken cancellationToken)
    {
        string hubUrl = $"{options.TargetUrl}/hubs/game";
        IReadOnlyList<DemoBotProfile> profiles = DemoBotScheduleBuilder.BuildProfiles(options.DemoBotCount);

        if (options.RoomCodes.Count > 0)
        {
            return await RunCrowdOnlyAsync(options, hubUrl, profiles, cancellationToken);
        }

        return await RunAutomatedHostGameAsync(options, hubUrl, profiles, cancellationToken);
    }

    internal static HubConnection BuildHubConnection(string hubUrl, string origin, string? hostCookie) =>
        new HubConnectionBuilder()
            .WithUrl(hubUrl, http =>
            {
                http.Transports = HttpTransportType.WebSockets;
                http.SkipNegotiation = true;
                http.Headers["Origin"] = origin;
                if (!string.IsNullOrWhiteSpace(hostCookie))
                {
                    http.Headers["Cookie"] = $"{AuthConstants.CookieName}={hostCookie}";
                }
            })
            .Build();

    private static async Task<int> RunAutomatedHostGameAsync(
        LoadTestOptions options,
        string hubUrl,
        IReadOnlyList<DemoBotProfile> profiles,
        CancellationToken cancellationToken)
    {
        string hostCookie;
        try
        {
            hostCookie = await CookieAuthHelper.ResolveOrMintHostCookieAsync(options, cancellationToken);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.Error.WriteLine("Tip: For zero-cookie remote crowd bots, create a room at /host and pass --room-code <CODE>.");
            Console.Error.WriteLine("     For remote automated hosting, pass MUSICALLY_AUTH_COOKIE=<cookie> or --host-cookie <cookie>.");
            return 1;
        }

        await using HubConnection hostConn = BuildHubConnection(hubUrl, options.Origin, hostCookie);

        object syncLock = new();
        TaskCompletionSource<bool>? humanJoinedTcs = null;
        TaskCompletionSource<(Guid RoundId, string PlaybackUri, int DurationMs)>? loadTrackTcs = null;
        TaskCompletionSource<(Guid RoundId, int RoundNumber, int TotalRounds, string TitleMask, string ArtistMask, int DurationMs)>? roundStartedTcs = null;
        TaskCompletionSource<(Guid RoundId, string Title, string Artist, IReadOnlyList<PlayerSummaryDto> Leaderboard)>? stageSummaryTcs = null;
        TaskCompletionSource<(int TotalRounds, IReadOnlyList<PlayerSummaryDto> FinalLeaderboard)>? gameEndedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        int baselineRosterCount = profiles.Count;
        bool lobbyWatchArmed = false;

        hostConn.On<int, IReadOnlyList<PlayerSummaryDto>>("RoomRosterUpdated", (activeCount, _) =>
        {
            lock (syncLock)
            {
                if (lobbyWatchArmed && activeCount > baselineRosterCount)
                {
                    humanJoinedTcs?.TrySetResult(true);
                }
            }
        });

        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, _, playbackUri, _, durationMs) =>
        {
            lock (syncLock)
            {
                loadTrackTcs?.TrySetResult((roundId, playbackUri, durationMs));
            }
        });

        hostConn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, roundNum, totalRounds, titleMask, artistMask, durationMs) =>
        {
            lock (syncLock)
            {
                roundStartedTcs?.TrySetResult((roundId, roundNum, totalRounds, titleMask, artistMask, durationMs));
            }
        });

        hostConn.On<SummaryDetailsDto>("StageSummaryUpdated", summary =>
        {
            lock (syncLock)
            {
                stageSummaryTcs?.TrySetResult((summary.RoundId, summary.SongTitle, summary.SongArtist, summary.PrimaryTop));
            }
        });

        hostConn.On<int, IReadOnlyList<PlayerSummaryDto>>("GameEnded", (totalRounds, finalLeaderboard) =>
        {
            gameEndedTcs.TrySetResult((totalRounds, finalLeaderboard));
        });

        using (CancellationTokenSource connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectCts.CancelAfter(options.ConnectTimeoutMs);
            await hostConn.StartAsync(connectCts.Token);
        }

        int songsPerRound = Math.Clamp(options.SongsPerRound, 1, 50);
        int roundsToPlay = Math.Clamp(options.Rounds, 1, 20);
        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "AutoHost",
            roundsToPlay,
            songsPerRound,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null,
            cancellationToken);

        await using HubConnection stageConn = BuildHubConnection(hubUrl, options.Origin, null);
        await stageConn.StartAsync(cancellationToken);
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!, cancellationToken);

        List<DemoBotClient> bots = new(profiles.Count);
        try
        {
            foreach (DemoBotProfile profile in profiles)
            {
                DemoBotClient bot = new(room.RoomCode, profile, logActivity: true);
                await bot.ConnectAndJoinAsync(hubUrl, options.Origin, options.OperationTimeoutMs, cancellationToken);
                bots.Add(bot);
            }

            // Let initial bot RoomRosterUpdated broadcasts settle before arming human-join detection.
            await Task.Delay(300, cancellationToken);
            TaskCompletionSource<bool> waitHumanTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (syncLock)
            {
                baselineRosterCount = bots.Count;
                humanJoinedTcs = waitHumanTcs;
                lobbyWatchArmed = true;
            }

            PrintBanner(
                options.TargetUrl,
                room.RoomCode,
                bots.Count,
                roundsToPlay,
                songsPerRound,
                room.DisplayToken,
                isCrowdOnly: false);

            if (!options.DemoNoWait && options.DemoLobbyWaitSeconds > 0)
            {
                await WaitForHumanJoinOrStartAsync(waitHumanTcs, options.DemoLobbyWaitSeconds, cancellationToken);
                await Task.Delay(1200, cancellationToken);
            }

            for (int r = 1; r <= roundsToPlay && !cancellationToken.IsCancellationRequested; r++)
            {
                for (int s = 1; s <= songsPerRound && !cancellationToken.IsCancellationRequested; s++)
                {
                    TaskCompletionSource<(Guid RoundId, string PlaybackUri, int DurationMs)> ltTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    TaskCompletionSource<(Guid RoundId, int RoundNumber, int TotalRounds, string TitleMask, string ArtistMask, int DurationMs)> rsTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    TaskCompletionSource<(Guid RoundId, string Title, string Artist, IReadOnlyList<PlayerSummaryDto> Leaderboard)> reTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

                    lock (syncLock)
                    {
                        loadTrackTcs = ltTcs;
                        roundStartedTcs = rsTcs;
                        stageSummaryTcs = reTcs;
                    }

                    await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken, cancellationToken);
                    (Guid roundId, string playbackUri, int _) = await ltTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(options.OperationTimeoutMs), cancellationToken);

                    await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, roundId, cancellationToken);
                    (Guid _, int roundNum, int _, string titleMask, string artistMask, int durationMs) =
                        await rsTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(options.OperationTimeoutMs), cancellationToken);

                    ResolvedDemoAnswer? knownAnswer = DemoTrackMaskResolver.TryResolveFromPlaybackUri(playbackUri)
                        ?? DemoTrackMaskResolver.TryResolveFromMasks(titleMask, artistMask);
                    string heading = songsPerRound > 1
                        ? $"Round {r}/{roundsToPlay} · Song {s}/{songsPerRound}"
                        : $"Round {roundNum}/{roundsToPlay}";
                    Console.WriteLine($"\n=== {heading} Started ({durationMs / 1000}s) ===");
                    Console.WriteLine($"  Title Mask : {titleMask}");
                    Console.WriteLine($"  Artist Mask: {artistMask}");

                    using CancellationTokenSource roundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    Task heartbeatTask = RunHostHeartbeatAsync(hostConn, room.RoomCode, room.HostToken, roundId, roundCts.Token);
                    Task[] botTasks = bots
                        .Select(b => b.ExecuteRoundScheduleAsync(
                            roundId,
                            DemoBotScheduleBuilder.BuildRoundSchedule(b.Profile, knownAnswer, roundNum, durationMs),
                            roundCts.Token))
                        .ToArray();

                    (Guid _, string cleanTitle, string artistName, IReadOnlyList<PlayerSummaryDto> leaderboard) =
                        await reTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(durationMs + 15000), cancellationToken);

                    await roundCts.CancelAsync();
                    await Task.WhenAll(botTasks.Append(heartbeatTask));

                    Console.WriteLine($"\n=== {heading} Ended: \"{cleanTitle}\" by {artistName} ===");
                    PrintLeaderboard("Leaderboard", leaderboard);

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        Console.WriteLine($"  Next transition in {options.DemoRoundSummaryPauseMs / 1000.0:F1}s...");
                        await Task.Delay(options.DemoRoundSummaryPauseMs, cancellationToken);
                    }
                }
            }

            if (!cancellationToken.IsCancellationRequested && !gameEndedTcs.Task.IsCompleted)
            {
                await hostConn.InvokeAsync("FinishGame", room.RoomCode, room.HostToken, cancellationToken);
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                (int totalPlayedRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard) =
                    await gameEndedTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(options.OperationTimeoutMs), cancellationToken);

                Console.WriteLine($"\n================ FINAL STANDINGS ({totalPlayedRounds} Rounds) ================");
                PrintLeaderboard("Final Podium", finalLeaderboard);
            }

            return 0;
        }
        finally
        {
            foreach (DemoBotClient bot in bots)
            {
                await bot.DisposeAsync();
            }
        }
    }

    private static async Task<int> RunCrowdOnlyAsync(
        LoadTestOptions options,
        string hubUrl,
        IReadOnlyList<DemoBotProfile> profiles,
        CancellationToken cancellationToken)
    {
        string roomCode = options.RoomCodes[0];
        ConcurrentDictionary<Guid, byte> seenRounds = new();
        TaskCompletionSource<bool> gameEndedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        List<DemoBotClient> bots = profiles.Select(p => new DemoBotClient(roomCode, p, logActivity: true)).ToList();
        DemoBotClient leadBot = bots[0];

        CancellationTokenSource? activeRoundCts = null;
        Task? activeRoundTask = null;
        object roundLock = new();

        void StartBotsForRound(Guid roundId, int roundNumber, string titleMask, string artistMask, int durationMs, int elapsedMs)
        {
            if (!seenRounds.TryAdd(roundId, 0))
            {
                return;
            }

            ResolvedDemoAnswer? knownAnswer = DemoTrackMaskResolver.TryResolveFromMasks(titleMask, artistMask);
            Console.WriteLine($"\n=== Round {roundNumber} Observed ({durationMs / 1000}s) [{(knownAnswer is not null ? "Demo Track" : "Custom Playlist")}] ===");

            lock (roundLock)
            {
                activeRoundCts?.Cancel();
                activeRoundCts?.Dispose();
                activeRoundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                CancellationToken token = activeRoundCts.Token;

                activeRoundTask = Task.WhenAll(bots.Select((b, idx) =>
                    b.AllowPlayerPass && idx % 10 == 9
                        ? b.TryPassSongAsync(roundId, token)
                        : b.ExecuteRoundScheduleAsync(
                            roundId,
                            DemoBotScheduleBuilder.BuildRoundSchedule(b.Profile, knownAnswer, roundNumber, durationMs, elapsedMs),
                            token)));
            }
        }

        leadBot.OnFullStateSync += snap =>
        {
            if (snap.Status == RoomStatus.Playing &&
                snap.CurrentRoundId is Guid roundId &&
                !string.IsNullOrEmpty(snap.CurrentTitleMask) &&
                !string.IsNullOrEmpty(snap.CurrentArtistMask))
            {
                StartBotsForRound(roundId, snap.RoundNumber, snap.CurrentTitleMask, snap.CurrentArtistMask, snap.DurationMs, snap.ElapsedMs);
            }
        };

        leadBot.OnRoundStarted += (roundId, roundNum, titleMask, artistMask, durationMs) =>
            StartBotsForRound(roundId, roundNum, titleMask, artistMask, durationMs, 0);

        leadBot.OnStageSummaryUpdated += (_, title, artist, leaderboard) =>
        {
            lock (roundLock)
            {
                activeRoundCts?.Cancel();
            }

            Console.WriteLine($"\n=== Round Ended: \"{title}\" by {artist} ===");
            PrintLeaderboard("Leaderboard", leaderboard);
        };

        leadBot.OnGameEnded += (totalRounds, finalLeaderboard) =>
        {
            lock (roundLock)
            {
                activeRoundCts?.Cancel();
            }

            Console.WriteLine($"\n================ FINAL STANDINGS ({totalRounds} Rounds) ================");
            PrintLeaderboard("Final Podium", finalLeaderboard);
            gameEndedTcs.TrySetResult(true);
        };

        try
        {
            // Join follower bots first so leadBot's FullStateSync can dispatch all bots immediately if a round is already live.
            for (int i = 1; i < bots.Count; i++)
            {
                await bots[i].ConnectAndJoinAsync(hubUrl, options.Origin, options.OperationTimeoutMs, cancellationToken);
            }

            await leadBot.ConnectAndJoinAsync(hubUrl, options.Origin, options.OperationTimeoutMs, cancellationToken);

            if (leadBot.LastMatchSettings is { CompetitionFormat: CompetitionFormat.Teams, AllowTeamCreationInLobby: true } teamSettings)
            {
                int maxSize = Math.Clamp(teamSettings.MaxTeamSize, 2, 12);
                int botsToAssign = Math.Max(0, bots.Count - Math.Min(2, Math.Max(0, bots.Count - 4)));
                int teamIndex = 0;
                int botCursor = 0;
                while (botCursor < botsToAssign)
                {
                    teamIndex++;
                    DemoBotClient captain = bots[botCursor++];
                    RoomTeamDto? created = await captain.CreateTeamAsync($"Team {teamIndex}", cancellationToken);
                    if (created is null)
                    {
                        continue;
                    }

                    for (int m = 1; m < maxSize && botCursor < botsToAssign; m++)
                    {
                        await bots[botCursor++].JoinTeamAsync(created.TeamCode, cancellationToken);
                    }
                }
            }

            PrintBanner(
                options.TargetUrl,
                roomCode,
                bots.Count,
                options.Rounds,
                options.SongsPerRound,
                displayToken: null,
                isCrowdOnly: true);

            try
            {
                await gameEndedTcs.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Graceful Ctrl+C exit.
            }

            if (activeRoundTask is not null)
            {
                try
                {
                    await activeRoundTask;
                }
                catch
                {
                    // Ignore cancellation cleanup.
                }
            }

            return 0;
        }
        finally
        {
            lock (roundLock)
            {
                activeRoundCts?.Cancel();
                activeRoundCts?.Dispose();
            }

            foreach (DemoBotClient bot in bots)
            {
                await bot.DisposeAsync();
            }
        }
    }

    private static async Task RunHostHeartbeatAsync(
        HubConnection hostConn,
        string roomCode,
        string hostToken,
        Guid roundId,
        CancellationToken roundStopToken)
    {
        Stopwatch sw = Stopwatch.StartNew();
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(roundStopToken))
            {
                int elapsedMs = Math.Max(0, (int)sw.ElapsedMilliseconds);
                await hostConn.InvokeAsync("SyncPlaybackTime", roomCode, hostToken, roundId, elapsedMs, roundStopToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected at StageSummaryUpdated.
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [!] Heartbeat stopped: {ex.Message}");
        }
    }

    private static async Task WaitForHumanJoinOrStartAsync(
        TaskCompletionSource<bool> humanJoinedTcs,
        int waitSeconds,
        CancellationToken cancellationToken)
    {
        Console.WriteLine($"Waiting up to {waitSeconds}s for you to join in your browser (or press Enter to start now)...");

        Task enterTask = !Console.IsInputRedirected
            ? Task.Run(() =>
            {
                try
                {
                    Console.ReadLine();
                }
                catch
                {
                    // Ignore non-interactive stdin close.
                }
            }, CancellationToken.None)
            : Task.Delay(Timeout.Infinite, cancellationToken);

        Task timeoutTask = Task.Delay(TimeSpan.FromSeconds(waitSeconds), cancellationToken);
        Task completed = await Task.WhenAny(humanJoinedTcs.Task, enterTask, timeoutTask);

        if (completed == humanJoinedTcs.Task)
        {
            Console.WriteLine("Human player detected in lobby! Starting Round 1...");
        }
        else if (completed == enterTask)
        {
            Console.WriteLine("Enter pressed! Starting Round 1...");
        }
        else
        {
            Console.WriteLine("Lobby wait timer reached; starting demo game with bots...");
        }
    }

    private static void PrintBanner(
        string targetUrl,
        string roomCode,
        int botCount,
        int rounds,
        int songsPerRound,
        string? displayToken,
        bool isCrowdOnly)
    {
        Console.WriteLine();
        Console.WriteLine("============================================================");
        Console.WriteLine(isCrowdOnly ? "  Musically Crowd Bots Attached!" : "  Musically Automated Demo Game Ready!");
        Console.WriteLine($"  Room Code : {roomCode}");
        Console.WriteLine($"  Join URL  : {targetUrl}/play/{roomCode}");
        string? stageUrl = BuildStageUrl(targetUrl, roomCode, displayToken);
        if (!string.IsNullOrWhiteSpace(stageUrl))
        {
            Console.WriteLine($"  Stage URL : {stageUrl}");
        }
        Console.WriteLine($"  Bot Crowd : {botCount} active players joined");
        if (!isCrowdOnly)
        {
            Console.WriteLine(songsPerRound > 1
                ? $"  Format    : {rounds} round(s) x {songsPerRound} song(s)"
                : $"  Rounds    : {rounds}");
            Console.WriteLine("  Tip       : Want speaker audio? Host on /host and pass --room-code <CODE>");
        }
        else
        {
            Console.WriteLine("  Status    : Waiting for host to advance rounds (Ctrl+C to exit)");
        }
        Console.WriteLine("============================================================");
    }

    private static void PrintLeaderboard(string heading, IReadOnlyList<PlayerSummaryDto> players)
    {
        Console.WriteLine($"--- {heading} (Top {players.Count}) ---");
        if (players.Count == 0)
        {
            Console.WriteLine("  (no players)");
            return;
        }

        for (int i = 0; i < players.Count; i++)
        {
            PlayerSummaryDto p = players[i];
            string roundGain = p.LastSongPoints is int pts ? $"+{pts}" : "-";
            Console.WriteLine($"  #{i + 1,2}  {p.DisplayName,-16}  {p.TotalScore,5} pts  (round: {roundGain,5})");
        }
    }
}
