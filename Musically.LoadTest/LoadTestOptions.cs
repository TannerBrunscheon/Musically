namespace Musically.LoadTest;

public enum LoadTestMode
{
    Auto,
    FullGame,
    PublicBurst,
    JoinExistingRooms,
    RampSweep,
    DemoGame
}

public sealed record RampStepSpec(int Rooms, int PlayersPerRoom)
{
    public int TotalPlayers => Rooms * PlayersPerRoom;
    public int TotalConnections => Rooms + TotalPlayers;
}

public sealed record LoadTestOptions
{
    public string TargetUrl { get; init; } = "https://musically-test.northforty.dev";
    public LoadTestMode Mode { get; init; } = LoadTestMode.Auto;
    public int Rooms { get; init; } = 20;
    public int PlayersPerRoom { get; init; } = 50;
    public int Rounds { get; init; } = 2;
    public int SongsPerRound { get; init; } = 1;
    public int GuessBurstWindowMs { get; init; } = 2000;
    public int WrongGuessPercent { get; init; } = 60;
    public int ReconnectStormPercent { get; init; } = 10;
    public int HttpConcurrency { get; init; } = 64;
    public int HttpRequestsPerEndpoint { get; init; } = 200;
    public int PublicWsConnections { get; init; } = 300;
    public int OperationTimeoutMs { get; init; } = 8000;
    public int ConnectTimeoutMs { get; init; } = 15000;
    public double GuessP95SlaMs { get; init; } = 100.0;
    public double ConnectP95SlaMs { get; init; } = 2000.0;
    public double MaxErrorPercent { get; init; } = 0.0;
    public bool EnableSlaGate { get; init; } = true;
    public string? HostCookie { get; init; }
    public string? DbConnectionString { get; init; }
    public IReadOnlyList<string> RoomCodes { get; init; } = [];
    public IReadOnlyList<RampStepSpec> RampSteps { get; init; } = [];
    public string? CrashContainerName { get; init; }
    public string? JsonOutputPath { get; init; }
    public string? MarkdownOutputPath { get; init; }
    public int DemoBotCount { get; init; } = 15;
    public int DemoLobbyWaitSeconds { get; init; } = 90;
    public int DemoRoundSummaryPauseMs { get; init; } = 8000;
    public bool DemoNoWait { get; init; }

    public string Origin => new Uri(TargetUrl).GetLeftPart(UriPartial.Authority);

    public static LoadTestOptions Parse(string[] args)
    {
        Dictionary<string, string?> map = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i];
            if (!raw.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            string key = raw[2..];
            int eq = key.IndexOf('=');
            if (eq > 0)
            {
                map[key[..eq]] = key[(eq + 1)..];
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                map[key] = args[++i];
            }
            else
            {
                map[key] = "true";
            }
        }

        string target = GetString(map, "target-url", Environment.GetEnvironmentVariable("TARGET_URL"))
            ?? "https://musically-test.northforty.dev";
        target = target.Trim().TrimEnd('/');

        string? hostCookie = GetString(
            map,
            "host-cookie",
            Environment.GetEnvironmentVariable("MUSICALLY_AUTH_COOKIE")
            ?? Environment.GetEnvironmentVariable("LOADTEST_HOST_COOKIE"));

        if (!string.IsNullOrWhiteSpace(hostCookie) &&
            hostCookie.StartsWith("musically.auth=", StringComparison.OrdinalIgnoreCase))
        {
            hostCookie = hostCookie["musically.auth=".Length..].Trim();
        }

        string? dbConn = GetString(
            map,
            "db-connection",
            Environment.GetEnvironmentVariable("MUSICALLY_DB_CONNECTION")
            ?? Environment.GetEnvironmentVariable("DBConnectionString"));

        string? rawRoomCodes = GetString(map, "room-codes", Environment.GetEnvironmentVariable("ROOM_CODES"));
        string? rawSingleRoomCode = GetString(map, "room-code", Environment.GetEnvironmentVariable("ROOM_CODE"));
        IReadOnlyList<string> roomCodes = ParseRoomCodes(string.Join(',', new[] { rawRoomCodes, rawSingleRoomCode }.Where(s => !string.IsNullOrWhiteSpace(s))));
        IReadOnlyList<RampStepSpec> rampSteps = ParseRampSteps(GetString(map, "ramp-steps", Environment.GetEnvironmentVariable("RAMP_STEPS")));

        LoadTestMode mode = ParseMode(GetString(map, "mode", Environment.GetEnvironmentVariable("LOADTEST_MODE")));
        if (rampSteps.Count > 0 && mode == LoadTestMode.Auto)
        {
            mode = LoadTestMode.RampSweep;
        }

        int defaultRounds = mode == LoadTestMode.DemoGame ? 5 : 2;

        return new LoadTestOptions
        {
            TargetUrl = target,
            Mode = mode,
            Rooms = Math.Clamp(GetInt(map, "rooms", 20), 1, 100),
            PlayersPerRoom = Math.Clamp(GetInt(map, "players-per-room", 50), 1, 500),
            Rounds = Math.Clamp(GetInt(map, "rounds", defaultRounds), 1, 20),
            SongsPerRound = Math.Clamp(GetInt(map, "songs-per-round", 1), 1, 50),
            GuessBurstWindowMs = Math.Clamp(GetInt(map, "burst-window-ms", 2000), 0, 20000),
            WrongGuessPercent = Math.Clamp(GetInt(map, "wrong-guess-pct", 60), 0, 100),
            ReconnectStormPercent = Math.Clamp(GetInt(map, "reconnect-pct", 10), 0, 100),
            HttpConcurrency = Math.Clamp(GetInt(map, "http-concurrency", 64), 1, 512),
            HttpRequestsPerEndpoint = Math.Clamp(GetInt(map, "http-requests", 200), 1, 10000),
            PublicWsConnections = Math.Clamp(GetInt(map, "ws-connections", 300), 1, 3000),
            OperationTimeoutMs = Math.Clamp(GetInt(map, "op-timeout-ms", 8000), 500, 60000),
            ConnectTimeoutMs = Math.Clamp(GetInt(map, "connect-timeout-ms", 15000), 1000, 60000),
            GuessP95SlaMs = GetDouble(map, "guess-p95-sla-ms", 100.0),
            ConnectP95SlaMs = GetDouble(map, "connect-p95-sla-ms", 2000.0),
            MaxErrorPercent = Math.Clamp(GetDouble(map, "max-error-pct", 0.0), 0.0, 100.0),
            EnableSlaGate = GetBool(map, "enable-sla-gate", true),
            HostCookie = string.IsNullOrWhiteSpace(hostCookie) ? null : hostCookie.Trim(),
            DbConnectionString = string.IsNullOrWhiteSpace(dbConn) ? null : dbConn.Trim(),
            RoomCodes = roomCodes,
            RampSteps = rampSteps,
            CrashContainerName = GetString(map, "crash-container", Environment.GetEnvironmentVariable("CRASH_CONTAINER")),
            JsonOutputPath = GetString(map, "json-out", Environment.GetEnvironmentVariable("LOADTEST_JSON_OUT")),
            MarkdownOutputPath = GetString(map, "md-out", Environment.GetEnvironmentVariable("LOADTEST_MD_OUT")),
            DemoBotCount = Math.Clamp(GetInt(map, "bots", 15), 1, 50),
            DemoLobbyWaitSeconds = Math.Clamp(GetInt(map, "lobby-wait-seconds", 90), 0, 600),
            DemoRoundSummaryPauseMs = Math.Clamp(GetInt(map, "summary-ms", 8000), 1000, 30000),
            DemoNoWait = GetBool(map, "no-wait", false)
        };
    }

    private static LoadTestMode ParseMode(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "full-game" or "full" => LoadTestMode.FullGame,
            "public-burst" or "public" => LoadTestMode.PublicBurst,
            "join-existing-rooms" or "join" => LoadTestMode.JoinExistingRooms,
            "ramp-sweep" or "ramp" => LoadTestMode.RampSweep,
            "demo-game" or "demo" => LoadTestMode.DemoGame,
            _ => LoadTestMode.Auto
        };

    private static IReadOnlyList<string> ParseRoomCodes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<RampStepSpec> ParseRampSteps(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        List<RampStepSpec> steps = [];
        foreach (string token in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = token.Split(['x', 'X', ':'], StringSplitOptions.TrimEntries);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], out int rooms) && rooms > 0 &&
                int.TryParse(parts[1], out int players) && players > 0)
            {
                steps.Add(new RampStepSpec(rooms, players));
            }
        }

        return steps;
    }

    private static string? GetString(IReadOnlyDictionary<string, string?> map, string key, string? fallback) =>
        map.TryGetValue(key, out string? val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;

    private static int GetInt(IReadOnlyDictionary<string, string?> map, string key, int fallback) =>
        map.TryGetValue(key, out string? raw) && int.TryParse(raw, out int parsed) ? parsed : fallback;

    private static double GetDouble(IReadOnlyDictionary<string, string?> map, string key, double fallback) =>
        map.TryGetValue(key, out string? raw) && double.TryParse(raw, out double parsed) ? parsed : fallback;

    private static bool GetBool(IReadOnlyDictionary<string, string?> map, string key, bool fallback) =>
        map.TryGetValue(key, out string? raw) && bool.TryParse(raw, out bool parsed) ? parsed : fallback;
}
