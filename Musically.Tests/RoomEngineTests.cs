using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Security;
using Npgsql;

namespace Musically.Tests;

public sealed class RoomEngineDatabaseFixture : IAsyncLifetime
{
    private const string SchemaName = "test_room_engine";
    private string? _adminConnectionString;

    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        _adminConnectionString = connectionString;
        await using (NpgsqlConnection adminConn = new(connectionString))
        {
            await adminConn.OpenAsync();
            try
            {
                await adminConn.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
            }
            catch (PostgresException)
            {
                // Ignore concurrent extension creation from sibling fixtures.
            }

            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
            await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
        {
            SearchPath = $"{SchemaName},public"
        };
        DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        string repoRoot = ResolveRepoRoot();
        string v2Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V2__core_game_tables.sql"));
        string v3Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V3__room_music_source.sql"));
        string v4Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V4__sixty_second_rounds_and_dual_solve.sql"));
        string v5Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V5__unique_usernames.sql"));
        string v6Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V6__rounds_and_songs_hierarchy.sql"));
        string v7Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V7__stage_display_token.sql"));
        string v8Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V8__round_queued_tracks.sql"));
        string v9Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V9__room_moderation_and_blocklist.sql"));
        string v10Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V10__room_options_and_reveal_speed.sql"));

        await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
        await using (NpgsqlCommand v2Cmd = new(v2Sql, schemaConn))
        {
            await v2Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v3Cmd = new(v3Sql, schemaConn))
        {
            await v3Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v4Cmd = new(v4Sql, schemaConn))
        {
            await v4Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v5Cmd = new(v5Sql, schemaConn))
        {
            await v5Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v6Cmd = new(v6Sql, schemaConn))
        {
            await v6Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v7Cmd = new(v7Sql, schemaConn))
        {
            await v7Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v8Cmd = new(v8Sql, schemaConn))
        {
            await v8Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v9Cmd = new(v9Sql, schemaConn))
        {
            await v9Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v10Cmd = new(v10Sql, schemaConn))
        {
            await v10Cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        if (!string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            await using NpgsqlConnection adminConn = new(_adminConnectionString);
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
        }
    }

    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
    }
}

public sealed class RoomEngineTests(RoomEngineDatabaseFixture fixture)
    : IClassFixture<RoomEngineDatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions SignalRJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    #region Test Doubles

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private readonly Lock _lock = new();
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_lock)
            {
                return _utcNow;
            }
        }

        public void Advance(TimeSpan delta)
        {
            lock (_lock)
            {
                _utcNow = _utcNow.Add(delta);
            }
        }
    }

    private sealed record RecordedBroadcast(string Target, string Method, object?[] Args);

    private sealed class RecordingGameClient(
        string target,
        ConcurrentQueue<RecordedBroadcast> log) : IGameClient
    {
        public Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs)
            => Record("LoadTrack", roundId, providerType, playbackUri, startOffsetMs, durationMs);

        public Task PlayerSolvedNotification(
            Guid playerId,
            string displayName,
            string target,
            int pointsAwarded,
            int totalScore,
            int solveTimeMs,
            bool fullySolved)
            => Record("PlayerSolvedNotification", playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved);

        public Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers)
            => Record("RoomRosterUpdated", activePlayerCount, topPlayers);

        public Task RoundStarted(
            Guid roundId,
            int roundNumber,
            int totalRounds,
            string initialTitleMask,
            string initialArtistMask,
            int durationMs)
            => Record("RoundStarted", roundId, roundNumber, totalRounds, initialTitleMask, initialArtistMask, durationMs);

        public Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals)
            => Record("RevealCharacters", roundId, reveals);

        public Task RoundPaused(Guid roundId, int elapsedMs)
            => Record("RoundPaused", roundId, elapsedMs);

        public Task RoundResumed(Guid roundId, int elapsedMs)
            => Record("RoundResumed", roundId, elapsedMs);

        public Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard)
            => Record("RoundEnded", roundId, title, artist, albumArtUrl, leaderboard);

        public Task SongContextUpdated(SongContextDto context)
            => Record("SongContextUpdated", context);

        public Task StageSummaryUpdated(SummaryDetailsDto summary)
            => Record("StageSummaryUpdated", summary);

        public Task StandingsUpdated(SummaryDetailsDto? summary, IReadOnlyList<PlayerSummaryDto> topPlayers)
            => Record("StandingsUpdated", summary, topPlayers);

        public Task ScoreboardRevealCompleted()
            => Record("ScoreboardRevealCompleted");

        public Task RoomOptionsUpdated(RoomOptionsDto options)
            => Record("RoomOptionsUpdated", options);

        public Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard)
            => Record("GameEnded", totalRounds, finalLeaderboard);

        public Task GuessAccepted(
            Guid roundId,
            string target,
            int pointsAwarded,
            int totalScore,
            int rankInRound,
            bool fullySolved)
            => Record("GuessAccepted", roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved);

        public Task GuessRejected(Guid roundId, string reason, int cooldownMs)
            => Record("GuessRejected", roundId, reason, cooldownMs);

        public Task FullStateSync(RoomSyncSnapshotDto snapshot)
            => Record("FullStateSync", snapshot);

        public Task HostSongMetadataUpdated(HostActiveSongDto song)
            => Record("HostSongMetadataUpdated", song);

        public Task RoomQueueUpdated(RoomQueueDto queue)
            => Record("RoomQueueUpdated", queue);

        public Task KickedFromRoom(string roomCode, string reason)
            => Record("KickedFromRoom", roomCode, reason);

        public Task DisplayTokenRevoked(string roomCode)
            => Record("DisplayTokenRevoked", roomCode);

        private Task Record(string method, params object?[] args)
        {
            log.Enqueue(new RecordedBroadcast(target, method, args));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingHubClients(ConcurrentQueue<RecordedBroadcast> log) : IHubClients<IGameClient>
    {
        public IGameClient All => new RecordingGameClient("all", log);
        public IGameClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => new RecordingGameClient("all-except", log);
        public IGameClient Client(string connectionId) => new RecordingGameClient($"client:{connectionId}", log);
        public IGameClient Clients(IReadOnlyList<string> connectionIds) => new RecordingGameClient("clients", log);
        public IGameClient Group(string groupName) => new RecordingGameClient(groupName, log);
        public IGameClient Groups(IReadOnlyList<string> groupNames) => new RecordingGameClient(string.Join(",", groupNames), log);
        public IGameClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new RecordingGameClient(groupName, log);
        public IGameClient User(string userId) => new RecordingGameClient($"user:{userId}", log);
        public IGameClient Users(IReadOnlyList<string> userIds) => new RecordingGameClient("users", log);
    }

    private sealed class RecordingGroupManager : IGroupManager
    {
        public ConcurrentQueue<(string Action, string ConnectionId, string GroupName)> Operations { get; } = new();

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Operations.Enqueue(("Add", connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Operations.Enqueue(("Remove", connectionId, groupName));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHubContext : IHubContext<GameHub, IGameClient>
    {
        public ConcurrentQueue<RecordedBroadcast> Broadcasts { get; } = new();
        public IHubClients<IGameClient> Clients { get; }
        public RecordingGroupManager GroupManager { get; } = new();
        public IGroupManager Groups => GroupManager;

        public FakeHubContext()
        {
            Clients = new RecordingHubClients(Broadcasts);
        }

        public List<RecordedBroadcast> GetByMethod(string method) =>
            Broadcasts.Where(b => b.Method == method).ToList();
    }

    private sealed class RecordingSolveEventSink : ISolveEventSink
    {
        public ConcurrentQueue<RoundSolveEvent> Events { get; } = new();

        public bool TryEnqueue(RoundSolveEvent evt)
        {
            Events.Enqueue(evt);
            return true;
        }

        public ValueTask EnqueueAsync(RoundSolveEvent evt, CancellationToken cancellationToken = default)
        {
            Events.Enqueue(evt);
            return ValueTask.CompletedTask;
        }

        public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StrictHotPathStateStore(IRoomStateStore inner) : IRoomStateStore
    {
        public bool FailOnAnyCall { get; set; }
        public int CallCount { get; private set; }

        private void CheckGuard(string methodName)
        {
            CallCount++;
            if (FailOnAnyCall)
            {
                throw new InvalidOperationException($"Unexpected DB/store call '{methodName}' during hot-path execution.");
            }
        }

        public Task<SelectedTrack> SelectNextTrackAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(SelectNextTrackAsync));
            return inner.SelectNextTrackAsync(roomCode, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundAsync(string roomCode, Guid hostUserId, string hostToken, int roundNumber, string maskedInitial, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundAsync));
            return inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundAsync(string roomCode, Guid hostUserId, string hostToken, int roundNumber, string maskedInitial, string providerType, IReadOnlyCollection<Guid>? allowedTrackIds, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundAsync));
            return inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundAsync(string roomCode, Guid hostUserId, string hostToken, int roundNumber, int gameRoundNumber, int songNumber, string maskedInitial, string? providerType, IReadOnlyCollection<Guid>? allowedTrackIds, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundAsync));
            return inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(string roomCode, Guid hostUserId, int roundNumber, string maskedInitial, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundForAutoAdvanceAsync));
            return inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(string roomCode, Guid hostUserId, int roundNumber, string maskedInitial, string providerType, IReadOnlyCollection<Guid>? allowedTrackIds, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundForAutoAdvanceAsync));
            return inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
        }

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(string roomCode, Guid hostUserId, int roundNumber, int gameRoundNumber, int songNumber, string maskedInitial, string? providerType, IReadOnlyCollection<Guid>? allowedTrackIds, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(StartRoundForAutoAdvanceAsync));
            return inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
        }

        public Task MarkPlaybackStartedAsync(string roomCode, Guid roundId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(MarkPlaybackStartedAsync));
            return inner.MarkPlaybackStartedAsync(roomCode, roundId, startedAtUtc, cancellationToken);
        }

        public Task MarkRoundPausedAsync(string roomCode, Guid roundId, DateTimeOffset pausedAtUtc, int lastKnownAudioOffsetMs = 0, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(MarkRoundPausedAsync));
            return inner.MarkRoundPausedAsync(roomCode, roundId, pausedAtUtc, lastKnownAudioOffsetMs, cancellationToken);
        }

        public Task MarkRoundResumedAsync(string roomCode, Guid roundId, int pausedDurationMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(MarkRoundResumedAsync));
            return inner.MarkRoundResumedAsync(roomCode, roundId, pausedDurationMs, lastKnownAudioOffsetMs, cancellationToken);
        }

        public Task UpdatePlaybackOffsetAsync(string roomCode, Guid roundId, int driftAdjustmentMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(UpdatePlaybackOffsetAsync));
            return inner.UpdatePlaybackOffsetAsync(roomCode, roundId, driftAdjustmentMs, lastKnownAudioOffsetMs, cancellationToken);
        }

        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(CompleteRoundAsync));
            return inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, cancellationToken);
        }

        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CompleteRoundPersistenceOptions options, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(CompleteRoundAsync));
            return inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, options, cancellationToken);
        }

        public Task FinishRoomAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(FinishRoomAsync));
            return inner.FinishRoomAsync(roomCode, cancellationToken);
        }

        public Task UpdateHeartbeatAsync(string roomCode, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(UpdateHeartbeatAsync));
            return inner.UpdateHeartbeatAsync(roomCode, ownerInstanceId, cancellationToken);
        }

        public Task UpdateHeartbeatsAsync(IReadOnlyCollection<string> roomCodes, string ownerInstanceId, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(UpdateHeartbeatsAsync));
            return inner.UpdateHeartbeatsAsync(roomCodes, ownerInstanceId, cancellationToken);
        }

        public Task UpdatePlayerConnectionAsync(string roomCode, string playerSessionId, bool isConnected, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(UpdatePlayerConnectionAsync));
            return inner.UpdatePlayerConnectionAsync(roomCode, playerSessionId, isConnected, cancellationToken);
        }

        public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(string ownerInstanceId, TimeSpan staleAfter, CancellationToken cancellationToken = default)
        {
            CheckGuard(nameof(ClaimAbandonedActiveRoomsAsync));
            return inner.ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, cancellationToken);
        }
    }

    private sealed class TestUserContext
    {
        public bool IsAuthenticated { get; set; }
        public Guid UserId { get; set; } = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        public string DisplayName { get; set; } = "Integration Host";
    }

    private sealed class TestCookieAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        TestUserContext userContext)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!userContext.IsAuthenticated)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsIdentity identity = new(
            [
                new Claim("sub", "integration-host-sub"),
                new Claim(MusicallyClaimTypes.UserId, userContext.UserId.ToString("D")),
                new Claim(MusicallyClaimTypes.DisplayName, userContext.DisplayName),
                new Claim(MusicallyClaimTypes.IsAdmin, "false")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme)));
        }
    }

    private static (
        RoomEngineService Engine,
        FakeHubContext Hub,
        RecordingSolveEventSink Sink,
        StrictHotPathStateStore Store,
        ManualTimeProvider Time) CreateEngine(
        IEnumerable<SelectedTrack>? tracks = null,
        DateTimeOffset? startTime = null)
    {
        ManualTimeProvider time = new(startTime ?? new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore baseStore = new(tracks ??
        [
            new SelectedTrack(
                Guid.Parse("11111111-1111-4111-8111-111111111111"),
                "Midnight Skyline (Radio Edit)",
                "Midnight Skyline",
                "Sample Quartet",
                "https://cdn.musically.test/art/midnight.jpg",
                "local",
                "/media/11111111-1111-4111-8111-111111111111",
                0,
                30000)
        ]);

        StrictHotPathStateStore strictStore = new(baseStore);
        RecordingSolveEventSink sink = new();
        FakeHubContext hub = new();

        RoomEngineService engine = new(
            directory,
            strictStore,
            sink,
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-test-1");

        return (engine, hub, sink, strictStore, time);
    }

    #endregion

    [Fact]
    public async Task SubmitGuess_And_Tick_PerformZeroDbCalls_And_EnforceCooldownAndPauseRejection()
    {
        (RoomEngineService engine, FakeHubContext hub, RecordingSolveEventSink sink, StrictHotPathStateStore store, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        string sid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Alice", "conn-p1");

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        RecordedBroadcast loadTrack = Assert.Single(hub.GetByMethod("LoadTrack"));
        Guid roundId = (Guid)loadTrack.Args[0]!;
        Assert.Equal(GameGroupNames.HostGroup(room.RoomCode), loadTrack.Target);

        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
        Assert.Single(hub.GetByMethod("RoundStarted"));

        // Enable strict zero-DB guard for the entire hot path (SubmitGuess + 250ms ticks)
        int callsBeforeHotPath = store.CallCount;
        store.FailOnAnyCall = true;

        // 1. Wrong guess -> GuessRejected("WrongGuess", 1000)
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Wrong Song", connectionId: "conn-p1");
        RecordedBroadcast wrongReject = Assert.Single(hub.GetByMethod("GuessRejected"));
        Assert.Equal("WrongGuess", wrongReject.Args[1]);
        Assert.Equal(1000, wrongReject.Args[2]);

        // 2. Retry within 500ms even with exact answer -> GuessRejected("Cooldown", 500)
        time.Advance(TimeSpan.FromMilliseconds(500));
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
        List<RecordedBroadcast> rejections = hub.GetByMethod("GuessRejected");
        Assert.Equal(2, rejections.Count);
        Assert.Equal("Cooldown", rejections[1].Args[1]);
        Assert.Equal(500, rejections[1].Args[2]);

        // 3. Advance past silence (0-4000ms) -> 250ms ticks emit RevealCharacters with ZERO DB calls
        time.Advance(TimeSpan.FromMilliseconds(5000)); // total 5500ms
        await engine.ProcessTickAsync();
        Assert.NotEmpty(hub.GetByMethod("RevealCharacters"));
        Assert.Equal(callsBeforeHotPath, store.CallCount);

        // 4. Correct artist guess FIRST -> GuessAccepted("artist") + PlayerSolvedNotification + SolveEvent, stays Playing!
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
        Assert.Equal(callsBeforeHotPath, store.CallCount);

        RecordedBroadcast acceptedArtist = Assert.Single(hub.GetByMethod("GuessAccepted"));
        Assert.Equal(roundId, acceptedArtist.Args[0]);
        Assert.Equal("artist", acceptedArtist.Args[1]);
        Assert.True((int)acceptedArtist.Args[2]! >= 75);
        Assert.Equal(1, acceptedArtist.Args[4]); // rank 1 for artist
        Assert.False((bool)acceptedArtist.Args[5]!); // not fullySolved yet

        // Repeating already-solved artist gives friendly AlreadySolvedArtist with 0 cooldown (never penalizes)
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
        RecordedBroadcast dupArtistReject = hub.GetByMethod("GuessRejected")[^1];
        Assert.Equal("AlreadySolvedArtist", dupArtistReject.Args[1]);
        Assert.Equal(0, dupArtistReject.Args[2]);

        // Tick does NOT end round yet because only Artist was solved!
        await engine.ProcessTickAsync();
        Assert.Empty(hub.GetByMethod("RoundEnded"));

        // 5. Solve remaining Title separately -> GuessAccepted("title", fullySolved=true)
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
        Assert.Equal(callsBeforeHotPath, store.CallCount);

        List<RecordedBroadcast> acceptedList = hub.GetByMethod("GuessAccepted");
        Assert.Equal(2, acceptedList.Count);
        RecordedBroadcast acceptedTitle = acceptedList[1];
        Assert.Equal(roundId, acceptedTitle.Args[0]);
        Assert.Equal("title", acceptedTitle.Args[1]);
        Assert.True((int)acceptedTitle.Args[2]! >= 75);
        Assert.Equal(1, acceptedTitle.Args[4]); // rank 1 for title
        Assert.True((bool)acceptedTitle.Args[5]!);

        List<RecordedBroadcast> hostNotifs = hub.GetByMethod("PlayerSolvedNotification");
        Assert.Equal(2, hostNotifs.Count);
        Assert.NotEqual(Guid.Parse(sid), (Guid)hostNotifs[0].Args[0]!); // Never leaks secret playerSessionId

        RoundSolveEvent[] sinkEvents = [.. sink.Events];
        Assert.Equal(2, sinkEvents.Length);
        Assert.Equal("artist", sinkEvents[0].SolveTarget);
        Assert.Equal("title", sinkEvents[1].SolveTarget);
        store.FailOnAnyCall = false;

        // 6. Duplicate guess after solving BOTH parts -> GuessRejected("AlreadySolved", 0)
        // Add a second player so round doesn't end on tick yet
        string sid2 = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "Bob", "conn-p2");
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
        Assert.Equal("AlreadySolved", hub.GetByMethod("GuessRejected")[^1].Args[1]);
    }

    [Fact]
    public async Task PauseAndResume_HandlesHostDisconnect3sGrace_Heartbeat6sGap_AndRejectsGuessesWhilePaused()
    {
        (RoomEngineService engine, FakeHubContext hub, RecordingSolveEventSink sink, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host-1");
        string sid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player One", "conn-p1");

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        // Advance to 5000ms (with host heartbeat) so some reveals happen
        time.Advance(TimeSpan.FromSeconds(5));
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 5000);
        await engine.ProcessTickAsync();
        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        string? maskBeforeDisconnect = state!.GetCurrentMask();
        int revealedCountBeforePause = state.RevealedIndices.Count;
        Assert.True(revealedCountBeforePause > 0);

        // 1. Host disconnects -> reconnects within 2s (< 3s grace) -> stays Playing!
        await engine.HandleDisconnectAsync("conn-host-1");
        time.Advance(TimeSpan.FromSeconds(2));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Playing, state.Status);
        Assert.Empty(hub.GetByMethod("RoundPaused"));

        RoomSyncSnapshotDto rejoinedSnap = await engine.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-2");
        Assert.Equal(RoomStatus.Playing, rejoinedSnap.Status);
        Assert.Null(state.HostDisconnectedAtUtc);

        // 2. Host disconnects again and stays gone >= 3s -> auto-pauses with RoundPaused!
        await engine.HandleDisconnectAsync("conn-host-2");
        time.Advance(TimeSpan.FromSeconds(3));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Paused, state.Status);
        string? maskAtPause = state.GetCurrentMask();
        int revealedCountAtPause = state.RevealedIndices.Count;
        RecordedBroadcast pausedMsg = Assert.Single(hub.GetByMethod("RoundPaused"));
        Assert.Equal(roundId, pausedMsg.Args[0]);
        int pausedAtElapsedMs = (int)pausedMsg.Args[1]!;
        Assert.Equal(10000, pausedAtElapsedMs);

        // 3. SubmitGuess while Paused MUST be rejected with "RoomPaused"
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
        RecordedBroadcast pausedReject = Assert.Single(hub.GetByMethod("GuessRejected"));
        Assert.Equal("RoomPaused", pausedReject.Args[1]);
        Assert.Empty(sink.Events);

        // 4. Advance wall clock 12s while paused -> ResumePlayback accumulates PausedDurationMs and preserves mask!
        time.Advance(TimeSpan.FromSeconds(12));
        await engine.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-3");
        await engine.ResumePlaybackAsync(room.RoomCode, hostId, room.HostToken, roundId, pausedAtElapsedMs);

        Assert.Equal(RoomStatus.Playing, state.Status);
        Assert.Equal(12000, state.PausedDurationMs);
        Assert.Equal(pausedAtElapsedMs, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
        Assert.Equal(revealedCountAtPause, state.RevealedIndices.Count);
        Assert.Equal(maskAtPause, state.GetCurrentMask());
        Assert.NotNull(maskBeforeDisconnect);
        RecordedBroadcast resumedMsg = Assert.Single(hub.GetByMethod("RoundResumed"));
        Assert.Equal(roundId, resumedMsg.Args[0]);
        Assert.Equal(pausedAtElapsedMs, (int)resumedMsg.Args[1]!);

        // 5. Heartbeat gap > 6s without host disconnect also triggers RoundPaused
        time.Advance(TimeSpan.FromMilliseconds(6100));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Paused, state.Status);
        Assert.Equal(2, hub.GetByMethod("RoundPaused").Count);
    }

    [Fact]
    public async Task DriftSync_IgnoresSub400ms_AppliesForwardAndBackwardOver400ms_AndDedupesRevealedIndices()
    {
        (RoomEngineService engine, FakeHubContext hub, _, StrictHotPathStateStore store, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        // 1. Within +/- 400ms -> DriftAdjustmentMs stays 0 and UpdatePlaybackOffsetAsync is NOT called
        time.Advance(TimeSpan.FromSeconds(5));
        int callsBeforeSync = store.CallCount;
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 5350);
        Assert.Equal(0, state!.DriftAdjustmentMs);
        Assert.Equal(callsBeforeSync, store.CallCount);

        // 2. Forward drift > 400ms (server 5000ms -> host audio 14000ms) -> jumps forward +9000ms
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 14000);
        Assert.Equal(9000, state.DriftAdjustmentMs);
        Assert.Equal(14000, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
        Assert.Equal(callsBeforeSync + 1, store.CallCount);

        await engine.ProcessTickAsync();
        List<(RevealTarget Target, int Index)> revealedAt14s = hub.GetByMethod("RevealCharacters")
            .SelectMany(b => (IReadOnlyList<CharRevealDto>)b.Args[1]!)
            .Select(r => (r.Target, r.Index))
            .ToList();
        Assert.NotEmpty(revealedAt14s);
        Assert.Equal(revealedAt14s.Count, revealedAt14s.Distinct().Count());
        int countAfter14s = revealedAt14s.Count;

        // 3. Backward drift > 400ms (server 14000ms -> host audio 8000ms) -> adjusts back to 8000ms
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 8000);
        Assert.Equal(8000, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
        Assert.Equal(countAfter14s, state.RevealedIndices.Count + state.RevealedArtistIndices.Count); // Never un-reveals

        // Advance from 8s back up to 14s in 250ms increments (with periodic 2s host heartbeats) -> ZERO duplicate RevealCharacters emitted!
        int broadcastCountBeforeRewindWalk = hub.GetByMethod("RevealCharacters").Count;
        for (int i = 0; i < 24; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            if ((i + 1) % 8 == 0)
            {
                await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 8000 + ((i + 1) * 250));
            }

            await engine.ProcessTickAsync();
        }

        Assert.Equal(broadcastCountBeforeRewindWalk, hub.GetByMethod("RevealCharacters").Count);

        // Advance past 14s to 28s with periodic heartbeats -> only remaining unrevealed indices are emitted
        for (int s = 0; s < 7; s++)
        {
            time.Advance(TimeSpan.FromSeconds(2));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 16000 + (s * 2000));
            await engine.ProcessTickAsync();
        }

        List<(RevealTarget Target, int Index)> allEmittedPositions = hub.GetByMethod("RevealCharacters")
            .SelectMany(b => (IReadOnlyList<CharRevealDto>)b.Args[1]!)
            .Select(r => (r.Target, r.Index))
            .ToList();
        Assert.Equal(allEmittedPositions.Count, allEmittedPositions.Distinct().Count());
    }

    [Fact]
    public async Task EarlyRoundEndGuard_And_FinishGame_RespectActivePlayersAndStateTransitions()
    {
        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        // Guard: 0 active players -> advancing to 5s does NOT end round early
        time.Advance(TimeSpan.FromSeconds(5));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Playing, state!.Status);
        Assert.Empty(hub.GetByMethod("RoundEnded"));

        // Add 2 active players; 1 solves -> still Playing
        string sid1 = Guid.NewGuid().ToString("D");
        string sid2 = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "Alice", "conn-1");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "Bob", "conn-2");

        await engine.SubmitGuessAsync(room.RoomCode, sid1, roundId, "Midnight Skyline", connectionId: "conn-1");
        await engine.SubmitGuessAsync(room.RoomCode, sid1, roundId, "Sample Quartet", connectionId: "conn-1");
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Playing, state.Status);

        // Cannot FinishGame while Playing
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.FinishGameAsync(room.RoomCode, hostId, room.HostToken));

        // 2nd active player disconnects -> remaining active player solved -> tick ends round early!
        await engine.HandleDisconnectAsync("conn-2");
        await engine.ProcessTickAsync();

        Assert.Equal(RoomStatus.RoundSummary, state.Status);
        RecordedBroadcast ended = Assert.Single(hub.GetByMethod("RoundEnded"));
        Assert.Equal(roundId, ended.Args[0]);
        Assert.Equal("Midnight Skyline", ended.Args[1]);
        Assert.Equal("Sample Quartet", ended.Args[2]);
        Assert.Equal("https://cdn.musically.test/art/midnight.jpg", ended.Args[3]);

        // FinishGame transitions RoundSummary -> Finished and emits GameEnded
        await engine.FinishGameAsync(room.RoomCode, hostId, room.HostToken);
        Assert.Equal(RoomStatus.Finished, state.Status);
        RecordedBroadcast gameEnded = Assert.Single(hub.GetByMethod("GameEnded"));
        Assert.Equal(5, gameEnded.Args[0]);
        IReadOnlyList<PlayerSummaryDto> finalBoard = Assert.IsAssignableFrom<IReadOnlyList<PlayerSummaryDto>>(gameEnded.Args[1]);
        Assert.Equal(2, finalBoard.Count);
    }

    [Fact]
    public async Task ConcurrentGuesses_UnderSemaphoreSlim_AssignUniqueRanksAndExactScores()
    {
        (RoomEngineService engine, FakeHubContext hub, RecordingSolveEventSink sink, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");

        const int playerCount = 40;
        List<(string Sid, string ConnId)> players = [];
        for (int i = 0; i < playerCount; i++)
        {
            string sid = Guid.NewGuid().ToString("D");
            string connId = $"conn-{i}";
            players.Add((sid, connId));
            await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, $"Player {i:D2}", connId);
        }

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        time.Advance(TimeSpan.FromSeconds(10));
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 10000);

        // Fire 2 concurrent guesses per player simultaneously (80 concurrent tasks hitting the room SemaphoreSlim)
        // 40 players race concurrently: submit Title twice (only 1 accepted per target) AND Artist once
        List<Task> tasks = [];
        foreach ((string sid, string connId) in players)
        {
            tasks.Add(engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: connId));
            tasks.Add(engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: connId));
        }

        await Task.WhenAll(tasks);

        List<RecordedBroadcast> acceptedTitle = hub.GetByMethod("GuessAccepted");
        List<RecordedBroadcast> rejected = hub.GetByMethod("GuessRejected");

        Assert.Equal(playerCount, acceptedTitle.Count);
        Assert.Equal(playerCount, rejected.Count);
        Assert.All(rejected, r => Assert.Equal("AlreadySolvedTitle", r.Args[1]));
        Assert.Equal(playerCount, sink.Events.Count);

        int[] ranks = acceptedTitle.Select(a => (int)a.Args[4]!).OrderBy(x => x).ToArray();
        Assert.Equal(Enumerable.Range(1, playerCount), ranks);

        // Not finished yet until all 40 active players solve Artist as well
        await engine.ProcessTickAsync();
        Assert.Empty(hub.GetByMethod("RoundEnded"));

        await Task.WhenAll(players.Select(p =>
            engine.SubmitGuessAsync(room.RoomCode, p.Sid, roundId, "Sample Quartet", connectionId: p.ConnId)));

        // Next tick detects all 40 active players solved BOTH Title & Artist and caps leaderboard to Top 15
        await engine.ProcessTickAsync();
        RecordedBroadcast roundEnded = Assert.Single(hub.GetByMethod("RoundEnded"));
        IReadOnlyList<PlayerSummaryDto> top15 = Assert.IsAssignableFrom<IReadOnlyList<PlayerSummaryDto>>(roundEnded.Args[4]);
        Assert.Equal(15, top15.Count);
    }

    [Fact]
    public async Task SignalRPayloads_StayStrictlyUnderByteBudgets()
    {
        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 10, "conn-host");

        // Join 25 players with maximum-length (40-char) display names
        string maxNamePrefix = new('A', 35);
        List<string> sessionIds = [];
        for (int i = 0; i < 25; i++)
        {
            string sid = Guid.NewGuid().ToString("D");
            sessionIds.Add(sid);
            await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, Guid.NewGuid(), $"{maxNamePrefix}{i:D5}", $"conn-p-{i}");
        }

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        for (int step = 0; step < 3; step++)
        {
            time.Advance(TimeSpan.FromSeconds(5));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, (step + 1) * 5000);
            await engine.ProcessTickAsync();
        }

        await engine.SubmitGuessAsync(room.RoomCode, sessionIds[0], roundId, "Midnight Skyline", connectionId: "conn-p-0");
        await engine.SubmitGuessAsync(room.RoomCode, sessionIds[1], roundId, "Wrong Title", connectionId: "conn-p-1");

        for (int step = 0; step < 4; step++)
        {
            time.Advance(TimeSpan.FromSeconds(4));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 15000 + ((step + 1) * 4000));
            await engine.ProcessTickAsync();
        }

        // Check < 1024 bytes for RevealCharacters, GuessAccepted, GuessRejected, PlayerSolvedNotification
        foreach (RecordedBroadcast b in hub.GetByMethod("RevealCharacters"))
        {
            int bytes = MeasureJsonBytes(new { roundId = b.Args[0], reveals = b.Args[1] });
            Assert.True(bytes < 1024, $"RevealCharacters payload exceeded 1 KB: {bytes} bytes");
        }

        RecordedBroadcast accepted = Assert.Single(hub.GetByMethod("GuessAccepted"));
        Assert.True(MeasureJsonBytes(new { roundId = accepted.Args[0], target = accepted.Args[1], pointsAwarded = accepted.Args[2], totalScore = accepted.Args[3], rankInRound = accepted.Args[4], fullySolved = accepted.Args[5] }) < 1024);

        RecordedBroadcast rejected = Assert.Single(hub.GetByMethod("GuessRejected"));
        Assert.True(MeasureJsonBytes(new { roundId = rejected.Args[0], reason = rejected.Args[1], cooldownMs = rejected.Args[2] }) < 1024);

        RecordedBroadcast solvedNotif = Assert.Single(hub.GetByMethod("PlayerSolvedNotification"));
        Assert.True(MeasureJsonBytes(new { playerId = solvedNotif.Args[0], displayName = solvedNotif.Args[1], target = solvedNotif.Args[2], pointsAwarded = solvedNotif.Args[3], totalScore = solvedNotif.Args[4], solveTimeMs = solvedNotif.Args[5], fullySolved = solvedNotif.Args[6] }) < 1024);

        // Check < 4096 bytes for Top-15 RoundEnded and FullStateSync (TopPlayers)
        RecordedBroadcast ended = Assert.Single(hub.GetByMethod("RoundEnded"));
        IReadOnlyList<PlayerSummaryDto> top15 = Assert.IsAssignableFrom<IReadOnlyList<PlayerSummaryDto>>(ended.Args[4]);
        Assert.Equal(15, top15.Count);

        int roundEndedBytes = MeasureJsonBytes(new
        {
            roundId = ended.Args[0],
            title = ended.Args[1],
            artist = ended.Args[2],
            albumArtUrl = ended.Args[3],
            leaderboard = top15
        });
        Assert.True(roundEndedBytes < 4096, $"RoundEnded payload exceeded 4 KB: {roundEndedBytes} bytes");

        int rosterBytes = MeasureJsonBytes(new
        {
            activePlayerCount = 25,
            topPlayers = top15
        });
        Assert.True(rosterBytes < 4096, $"RoomRosterUpdated payload exceeded 4 KB: {rosterBytes} bytes");

        RecordedBroadcast stageSummary = Assert.Single(hub.GetByMethod("StageSummaryUpdated"));
        SummaryDetailsDto summaryDto = Assert.IsType<SummaryDetailsDto>(stageSummary.Args[0]);
        int summaryBytes = MeasureJsonBytes(summaryDto);
        Assert.True(summaryBytes < 4096, $"StageSummaryUpdated payload exceeded 4 KB: {summaryBytes} bytes");
    }

    [Fact]
    public async Task CrashRecovery_ClaimsStaleRoomFromPostgres_ReconstructsState_AndSyncsClients()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        // Seed host + track + room + active round + players + 1 solve in Postgres
        Guid hostUserId = Guid.NewGuid();
        Guid trackId = Guid.NewGuid();
        string roomCode = "RECOV1";
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        Guid roundId = Guid.NewGuid();
        string p1Sid = Guid.NewGuid().ToString("D");
        string p2Sid = Guid.NewGuid().ToString("D");

        DateTimeOffset now = new(2026, 12, 2, 18, 0, 0, TimeSpan.Zero);
        DateTimeOffset startedAt = now.AddSeconds(-15);
        DateTimeOffset staleHeartbeat = now.AddSeconds(-10); // > 5s stale

        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, 'sub-recov', 'host@recov.test', 'Host Recov');

                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, album_art_url, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', 'Midnight Skyline (Radio Edit)', 'Midnight Skyline', 'Sample Quartet', 'https://cdn.test/art.jpg', '/media/track1', 0, 30000, true);

                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, current_round_number, total_rounds, owner_instance_id, heartbeat_utc)
                VALUES (@RoomCode, @UserId, 'Host Recov', @HostTokenHash, 'Playing', 1, 10, 'dead-node-1', @StaleHeartbeat);

                INSERT INTO rounds (round_id, room_code, round_number, track_id, reveal_seed, started_at_utc, paused_duration_ms, drift_adjustment_ms, last_known_audio_offset_ms)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, 12345, @StartedAt, 0, 0, 14800);

                INSERT INTO room_players (room_code, player_session_id, display_name, total_score, is_connected)
                VALUES
                    (@RoomCode, @P1Sid, 'Solver One', 575, true),
                    (@RoomCode, @P2Sid, 'Pending Two', 0, true);

                INSERT INTO round_results (round_id, room_code, round_number, track_id, player_session_id, solve_target, points_awarded, solve_time_ms)
                VALUES
                    (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'title', 300, 10000),
                    (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'artist', 275, 11000);
                """,
                new
                {
                    UserId = hostUserId,
                    TrackId = trackId,
                    RoomCode = roomCode,
                    HostTokenHash = hostTokenHash,
                    StaleHeartbeat = staleHeartbeat.UtcDateTime,
                    RoundId = roundId,
                    StartedAt = startedAt.UtcDateTime,
                    P1Sid = p1Sid,
                    P2Sid = p2Sid
                });
        }

        // Wait briefly against real Postgres now() so heartbeat_utc < now() - 5s is satisfied
        // (Use wall-clock stale timestamp relative to DateTimeOffset.UtcNow!)
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            DateTime realStale = DateTime.UtcNow.AddSeconds(-15);
            DateTime realStarted = DateTime.UtcNow.AddSeconds(-15);
            await conn.ExecuteAsync(
                """
                UPDATE rooms SET heartbeat_utc = @RealStale WHERE room_code = @RoomCode;
                UPDATE rounds SET started_at_utc = @RealStarted WHERE round_id = @RoundId;
                """,
                new { RealStale = realStale, RealStarted = realStarted, RoomCode = roomCode, RoundId = roundId });
        }

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        FakeHubContext hub = new();
        RecordingSolveEventSink sink = new();
        RoomEngineService recoveryEngine = new(
            directory,
            stateStore,
            sink,
            hub,
            NullLogger<RoomEngineService>.Instance,
            TimeProvider.System,
            "live-node-2");

        await recoveryEngine.ProcessHeartbeatAndRecoveryAsync();

        // Verify ownership claimed in Postgres and runtime state reconstructed
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            string? owner = await conn.ExecuteScalarAsync<string>(
                "SELECT owner_instance_id FROM rooms WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            Assert.Equal("live-node-2", owner);
        }

        Assert.True(recoveryEngine.TryGetRoom(roomCode, out RoomRuntimeState? recoveredState));
        Assert.Equal(RoomStatus.Playing, recoveredState!.Status);
        Assert.NotEmpty(hub.GetByMethod("RevealCharacters")); // Catch-up deltas emitted

        // Reconnecting player gets live mask, elapsedMs, HasSolvedCurrentRound=true (both title & artist), and ZERO Host playback secrets
        PlayerJoinResult p1Sync = await recoveryEngine.JoinRoomAsPlayerAsync(roomCode, p1Sid, null, "Solver One", "conn-p1");
        Assert.Equal(roundId, p1Sync.Snapshot.CurrentRoundId);
        Assert.True(p1Sync.Snapshot.HasSolvedTitle);
        Assert.True(p1Sync.Snapshot.HasSolvedArtist);
        Assert.True(p1Sync.Snapshot.HasSolvedCurrentRound);
        Assert.Equal(575, p1Sync.Snapshot.CallerTotalScore);
        Assert.True(p1Sync.Snapshot.ElapsedMs >= 14000);
        Assert.Null(p1Sync.Snapshot.HostPlaybackUri);
        Assert.Null(p1Sync.Snapshot.HostPlaybackProvider);

        // Reconnecting host gets HostPlaybackUri & offsets
        RoomSyncSnapshotDto hostSync = await recoveryEngine.JoinRoomAsHostAsync(roomCode, hostToken, hostUserId, "conn-host");
        Assert.Equal("/media/track1", hostSync.HostPlaybackUri);
        Assert.Equal("local", hostSync.HostPlaybackProvider);
        Assert.Equal(14800, hostSync.HostLastKnownAudioOffsetMs);
    }

    [Fact]
    public async Task SignalRHub_EndToEnd_RoundLifecycle_WorksOverWebSockets()
    {
        TestUserContext userContext = new() { IsAuthenticated = true };
        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configBuilder) =>
                {
                    configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["DBConnectionString"] = null,
                        ["Cors:AllowedOrigins:0"] = "https://musically.test"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(userContext);
                    const string testScheme = "TestCookie";
                    services.AddAuthentication(options =>
                        {
                            options.DefaultScheme = testScheme;
                            options.DefaultAuthenticateScheme = testScheme;
                            options.DefaultChallengeScheme = testScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(testScheme, _ => { });
                });
            });

        // Seed a single known track so the player guess matches deterministically
        InMemoryRoomStateStore inMemoryStore = Assert.IsType<InMemoryRoomStateStore>(
            factory.Services.GetRequiredService<IRoomStateStore>());
        inMemoryStore.SetTracks(
        [
            new SelectedTrack(
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                "Golden Hour Drive (2024 Remaster)",
                "Golden Hour Drive",
                "The Neon Pines",
                null,
                "local",
                "/media/22222222-2222-4222-8222-222222222222",
                0,
                60000)
        ]);

        TaskCompletionSource<(Guid RoundId, string Provider, string Uri)> loadTrackTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string InitialTitleMask, string InitialArtistMask)> roundStartedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string Reason)> guessRejectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<(Guid RoundId, string Target, int Points, int TotalScore, int Rank, bool FullySolved)> acceptedGuesses = [];
        TaskCompletionSource<bool> bothSolvedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Guid> playerSolvedNotifTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string Title)> roundEndedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> gameEndedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool playerReceivedLoadTrack = false;

        await using HubConnection hostConn = CreateWsConnection(factory);
        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, provider, uri, _, _) =>
        {
            loadTrackTcs.TrySetResult((roundId, provider, uri));
        });
        hostConn.On<Guid, string, string, int, int, int, bool>("PlayerSolvedNotification", (playerId, _, _, _, _, _, _) =>
        {
            playerSolvedNotifTcs.TrySetResult(playerId);
        });

        await hostConn.StartAsync();
        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>("CreateRoom", "DJ Test", 5, "local", null);

        userContext.IsAuthenticated = false;
        await using HubConnection playerConn = CreateWsConnection(factory);
        playerConn.On<Guid, string, string, int, int>("LoadTrack", (_, _, _, _, _) =>
        {
            playerReceivedLoadTrack = true;
        });
        playerConn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, _, _, titleMask, artistMask, _) =>
        {
            roundStartedTcs.TrySetResult((roundId, titleMask, artistMask));
        });
        playerConn.On<Guid, string, int>("GuessRejected", (roundId, reason, _) =>
        {
            guessRejectedTcs.TrySetResult((roundId, reason));
        });
        playerConn.On<Guid, string, int, int, int, bool>("GuessAccepted", (roundId, target, points, total, rank, fullySolved) =>
        {
            lock (acceptedGuesses)
            {
                acceptedGuesses.Add((roundId, target, points, total, rank, fullySolved));
                if (fullySolved)
                {
                    bothSolvedTcs.TrySetResult(true);
                }
            }
        });
        playerConn.On<Guid, string, string, string?, IReadOnlyList<PlayerSummaryDto>>("RoundEnded", (roundId, title, _, _, _) =>
        {
            roundEndedTcs.TrySetResult((roundId, title));
        });
        playerConn.On<int, IReadOnlyList<PlayerSummaryDto>>("GameEnded", (totalRounds, _) =>
        {
            gameEndedTcs.TrySetResult(totalRounds);
        });

        await playerConn.StartAsync();
        string playerSid = Guid.NewGuid().ToString("D");
        await playerConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, playerSid, "Guest Listener");

        userContext.IsAuthenticated = true;
        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        (Guid roundId, string provider, string uri) = await loadTrackTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("local", provider);
        Assert.Equal("/media/22222222-2222-4222-8222-222222222222", uri);
        Assert.False(playerReceivedLoadTrack);

        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, roundId);
        (Guid startedRoundId, string titleMask, string artistMask) = await roundStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(roundId, startedRoundId);
        Assert.Equal("______ ____ _____", titleMask);
        Assert.Equal("___ ____ _____", artistMask);

        // Wrong guess then wait 1.05s cooldown then solve Artist first & Title second
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "Wrong Title");
        (_, string rejectReason) = await guessRejectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("WrongGuess", rejectReason);

        await Task.Delay(1100);
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "The Neon Pines");
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "Golden Hour Drive");
        await bothSolvedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, acceptedGuesses.Count);
        Assert.Equal("artist", acceptedGuesses[0].Target);
        Assert.False(acceptedGuesses[0].FullySolved);
        Assert.Equal("title", acceptedGuesses[1].Target);
        Assert.True(acceptedGuesses[1].FullySolved);
        Assert.Equal(1, acceptedGuesses[1].Rank);

        Guid notifiedPublicId = await playerSolvedNotifTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(Guid.Parse(playerSid), notifiedPublicId);

        // Tick loop ends the round early within ~250ms because the only active player solved
        (Guid endedRoundId, string endedTitle) = await roundEndedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(roundId, endedRoundId);
        Assert.Equal("Golden Hour Drive", endedTitle);

        await hostConn.InvokeAsync("SetAutoAdvance", room.RoomCode, room.HostToken, true, 5000);
        await Assert.ThrowsAsync<HubException>(() =>
            playerConn.InvokeAsync("SetAutoAdvance", room.RoomCode, room.HostToken, false, 5000));

        await hostConn.InvokeAsync("FinishGame", room.RoomCode, room.HostToken);
        int finishedRounds = await gameEndedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, finishedRounds);
    }

    [Fact]
    public async Task PlayerJoinsColdRoomBeforeHost_HostJoinAndRecoverPopulateHostUserId_AllowingFinishGame()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new(
        [
            new SelectedTrack(
                Guid.Parse("33333333-3333-4333-8333-333333333333"),
                "Paper Lanterns",
                "Paper Lanterns",
                "glass & cedar",
                null,
                "local",
                "/media/33333333-3333-4333-8333-333333333333",
                0,
                30000)
        ]);
        FakeHubContext hub = new();
        RecordingSolveEventSink sink = new();
        RoomEngineService engine = new(
            directory,
            stateStore,
            sink,
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-cold");

        // Room created out-of-band (e.g. before restart while in Lobby)
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await directory.CreateRoomAsync(hostId, "Cold Host", 5, "node-old");
        stateStore.RegisterRoom(created.RoomCode, hostId, SecurityGuards.HashHostToken(created.HostToken), 5, "node-old");

        // Player joins cold room BEFORE host reconnects
        string playerSid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(created.RoomCode, playerSid, null, "Early Player", "conn-p1");

        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(Guid.Empty, state!.HostUserId);

        // Host joins -> must populate HostUserId so StartNextRound & FinishGame succeed
        await engine.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, hostId, "conn-host-1");
        Assert.Equal(hostId, state.HostUserId);

        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);
        await engine.SubmitGuessAsync(created.RoomCode, playerSid, roundId, "Paper Lanterns", connectionId: "conn-p1");
        await engine.SubmitGuessAsync(created.RoomCode, playerSid, roundId, "glass & cedar", connectionId: "conn-p1");
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // Also test RecoverHostToken path on a second cold room where player joined first
        CreateRoomResultDto created2 = await directory.CreateRoomAsync(hostId, "Cold Host 2", 5, "node-old");
        stateStore.RegisterRoom(created2.RoomCode, hostId, SecurityGuards.HashHostToken(created2.HostToken), 5, "node-old");
        await engine.JoinRoomAsPlayerAsync(created2.RoomCode, Guid.NewGuid().ToString("D"), null, "Early Player 2", "conn-p2");
        (CreateRoomResultDto recovered2, _) = await engine.RecoverHostTokenAsync(created2.RoomCode, hostId, "conn-host-2");
        Assert.True(engine.TryGetRoom(created2.RoomCode, out RoomRuntimeState? state2));
        Assert.Equal(hostId, state2!.HostUserId);

        // FinishGame succeeds on room 1 (HostUserId properly populated)
        await engine.FinishGameAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(RoomStatus.Finished, state.Status);
        _ = recovered2;
    }

    private sealed class CancelAfterStartStore(IRoomStateStore inner, CancellationTokenSource cts) : IRoomStateStore
    {
        public Task<SelectedTrack> SelectNextTrackAsync(string roomCode, CancellationToken cancellationToken = default)
            => inner.SelectNextTrackAsync(roomCode, cancellationToken);

        public async Task<StartedRoundRecord> StartRoundAsync(
            string roomCode,
            Guid hostUserId,
            string hostToken,
            int roundNumber,
            string maskedInitial,
            CancellationToken cancellationToken = default)
        {
            StartedRoundRecord result = await inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, cancellationToken);
            // Simulate caller connection abort immediately after DB commit
            cts.Cancel();
            return result;
        }

        public async Task<StartedRoundRecord> StartRoundAsync(
            string roomCode,
            Guid hostUserId,
            string hostToken,
            int roundNumber,
            string maskedInitial,
            string providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            CancellationToken cancellationToken = default)
        {
            StartedRoundRecord result = await inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
            // Simulate caller connection abort immediately after DB commit
            cts.Cancel();
            return result;
        }

        public async Task<StartedRoundRecord> StartRoundAsync(
            string roomCode,
            Guid hostUserId,
            string hostToken,
            int roundNumber,
            int gameRoundNumber,
            int songNumber,
            string maskedInitial,
            string? providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            CancellationToken cancellationToken = default)
        {
            StartedRoundRecord result = await inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);
            cts.Cancel();
            return result;
        }

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
            string roomCode,
            Guid hostUserId,
            int roundNumber,
            string maskedInitial,
            CancellationToken cancellationToken = default)
            => inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, cancellationToken);

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
            string roomCode,
            Guid hostUserId,
            int roundNumber,
            string maskedInitial,
            string providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            CancellationToken cancellationToken = default)
            => inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

        public Task MarkPlaybackStartedAsync(string roomCode, Guid roundId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken = default)
            => inner.MarkPlaybackStartedAsync(roomCode, roundId, startedAtUtc, cancellationToken);
        public Task MarkRoundPausedAsync(string roomCode, Guid roundId, DateTimeOffset pausedAtUtc, int lastKnownAudioOffsetMs = 0, CancellationToken cancellationToken = default)
            => inner.MarkRoundPausedAsync(roomCode, roundId, pausedAtUtc, lastKnownAudioOffsetMs, cancellationToken);
        public Task MarkRoundResumedAsync(string roomCode, Guid roundId, int pausedDurationMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
            => inner.MarkRoundResumedAsync(roomCode, roundId, pausedDurationMs, lastKnownAudioOffsetMs, cancellationToken);
        public Task UpdatePlaybackOffsetAsync(string roomCode, Guid roundId, int driftAdjustmentMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
            => inner.UpdatePlaybackOffsetAsync(roomCode, roundId, driftAdjustmentMs, lastKnownAudioOffsetMs, cancellationToken);
        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CancellationToken cancellationToken = default)
            => inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, cancellationToken);
        public Task FinishRoomAsync(string roomCode, CancellationToken cancellationToken = default)
            => inner.FinishRoomAsync(roomCode, cancellationToken);
        public Task UpdateHeartbeatAsync(string roomCode, string ownerInstanceId, CancellationToken cancellationToken = default)
            => inner.UpdateHeartbeatAsync(roomCode, ownerInstanceId, cancellationToken);
        public Task UpdateHeartbeatsAsync(IReadOnlyCollection<string> roomCodes, string ownerInstanceId, CancellationToken cancellationToken = default)
            => inner.UpdateHeartbeatsAsync(roomCodes, ownerInstanceId, cancellationToken);
        public Task UpdatePlayerConnectionAsync(string roomCode, string playerSessionId, bool isConnected, CancellationToken cancellationToken = default)
            => inner.UpdatePlayerConnectionAsync(roomCode, playerSessionId, isConnected, cancellationToken);
        public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(string ownerInstanceId, TimeSpan staleAfter, CancellationToken cancellationToken = default)
            => inner.ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, cancellationToken);
    }

    [Fact]
    public async Task StartNextRound_CancellationAfterStoreCommit_ClearsIsStartingRoundAndCompletesTransition()
    {
        using CancellationTokenSource cts = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore baseStore = new();
        CancelAfterStartStore store = new(baseStore, cts);
        FakeHubContext hub = new();
        RoomEngineService engine = new(
            directory,
            store,
            new RecordingSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-cancel");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken, cts.Token);

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Assert.False(state!.IsStartingRound);
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.NotNull(state.CurrentRound);
        Assert.Single(hub.GetByMethod("LoadTrack"));
    }

    private sealed class InterceptingRoomStateStore(
        IRoomStateStore inner,
        Func<string, Guid, DateTimeOffset, CancellationToken, Task>? onCompleteRound = null,
        Func<string, TimeSpan, CancellationToken, Task<IReadOnlyList<RecoveredRoomRecord>>>? onClaimAbandoned = null)
        : IRoomStateStore
    {
        public Task<SelectedTrack> SelectNextTrackAsync(string roomCode, CancellationToken cancellationToken = default)
            => inner.SelectNextTrackAsync(roomCode, cancellationToken);

        public Task<StartedRoundRecord> StartRoundAsync(
            string roomCode,
            Guid hostUserId,
            string hostToken,
            int roundNumber,
            string maskedInitial,
            CancellationToken cancellationToken = default)
            => inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, cancellationToken);

        public Task<StartedRoundRecord> StartRoundAsync(
            string roomCode,
            Guid hostUserId,
            string hostToken,
            int roundNumber,
            string maskedInitial,
            string providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            CancellationToken cancellationToken = default)
            => inner.StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
            string roomCode,
            Guid hostUserId,
            int roundNumber,
            string maskedInitial,
            CancellationToken cancellationToken = default)
            => inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, cancellationToken);

        public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
            string roomCode,
            Guid hostUserId,
            int roundNumber,
            string maskedInitial,
            string providerType,
            IReadOnlyCollection<Guid>? allowedTrackIds,
            CancellationToken cancellationToken = default)
            => inner.StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

        public Task MarkPlaybackStartedAsync(string roomCode, Guid roundId, DateTimeOffset startedAtUtc, CancellationToken cancellationToken = default)
            => inner.MarkPlaybackStartedAsync(roomCode, roundId, startedAtUtc, cancellationToken);

        public Task MarkRoundPausedAsync(string roomCode, Guid roundId, DateTimeOffset pausedAtUtc, int lastKnownAudioOffsetMs = 0, CancellationToken cancellationToken = default)
            => inner.MarkRoundPausedAsync(roomCode, roundId, pausedAtUtc, lastKnownAudioOffsetMs, cancellationToken);

        public Task MarkRoundResumedAsync(string roomCode, Guid roundId, int pausedDurationMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
            => inner.MarkRoundResumedAsync(roomCode, roundId, pausedDurationMs, lastKnownAudioOffsetMs, cancellationToken);

        public Task UpdatePlaybackOffsetAsync(string roomCode, Guid roundId, int driftAdjustmentMs, int lastKnownAudioOffsetMs, CancellationToken cancellationToken = default)
            => inner.UpdatePlaybackOffsetAsync(roomCode, roundId, driftAdjustmentMs, lastKnownAudioOffsetMs, cancellationToken);

        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CancellationToken cancellationToken = default)
            => onCompleteRound is not null
                ? onCompleteRound(roomCode, roundId, endedAtUtc, cancellationToken)
                : inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, cancellationToken);

        public Task CompleteRoundAsync(string roomCode, Guid roundId, DateTimeOffset endedAtUtc, CompleteRoundPersistenceOptions options, CancellationToken cancellationToken = default)
            => onCompleteRound is not null
                ? onCompleteRound(roomCode, roundId, endedAtUtc, cancellationToken)
                : inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, options, cancellationToken);

        public Task FinishRoomAsync(string roomCode, CancellationToken cancellationToken = default)
            => inner.FinishRoomAsync(roomCode, cancellationToken);

        public Task UpdateHeartbeatAsync(string roomCode, string ownerInstanceId, CancellationToken cancellationToken = default)
            => inner.UpdateHeartbeatAsync(roomCode, ownerInstanceId, cancellationToken);

        public Task UpdateHeartbeatsAsync(IReadOnlyCollection<string> roomCodes, string ownerInstanceId, CancellationToken cancellationToken = default)
            => inner.UpdateHeartbeatsAsync(roomCodes, ownerInstanceId, cancellationToken);

        public Task UpdatePlayerConnectionAsync(string roomCode, string playerSessionId, bool isConnected, CancellationToken cancellationToken = default)
            => inner.UpdatePlayerConnectionAsync(roomCode, playerSessionId, isConnected, cancellationToken);

        public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(string ownerInstanceId, TimeSpan staleAfter, CancellationToken cancellationToken = default)
            => onClaimAbandoned is not null
                ? onClaimAbandoned(ownerInstanceId, staleAfter, cancellationToken)
                : inner.ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, cancellationToken);
    }

    [Fact]
    public async Task ProcessTickAsync_SlowCompleteRoundInRoomA_DoesNotStallRoomBTick()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore baseStore = new(
        [
            new SelectedTrack(
                Guid.Parse("44444444-4444-4444-8444-444444444444"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/44444444-4444-4444-8444-444444444444",
                0,
                30000)
        ]);

        TaskCompletionSource<bool> roomAEnteredComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseRoomAComplete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string slowRoomCode = string.Empty;

        InterceptingRoomStateStore store = new(
            baseStore,
            onCompleteRound: async (code, roundId, endedAtUtc, ct) =>
            {
                if (string.Equals(code, slowRoomCode, StringComparison.Ordinal))
                {
                    roomAEnteredComplete.TrySetResult(true);
                    await releaseRoomAComplete.Task.WaitAsync(ct);
                    await baseStore.CompleteRoundAsync(code, roundId, endedAtUtc, ct);
                    return;
                }

                await baseStore.CompleteRoundAsync(code, roundId, endedAtUtc, ct);
            });

        FakeHubContext hub = new();
        RoomEngineService engine = new(
            directory,
            store,
            new RecordingSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-fanout");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto roomA = await engine.CreateRoomAsync(hostId, "Host A", 5, "conn-host-a");
        CreateRoomResultDto roomB = await engine.CreateRoomAsync(hostId, "Host B", 5, "conn-host-b");
        slowRoomCode = roomA.RoomCode;

        string playerSidA = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(roomA.RoomCode, playerSidA, null, "Solver A", "conn-pa");

        await engine.StartNextRoundAsync(roomA.RoomCode, hostId, roomA.HostToken);
        Guid roundIdA = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomA.RoomCode)).Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA);

        await engine.StartNextRoundAsync(roomB.RoomCode, hostId, roomB.HostToken);
        Guid roundIdB = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomB.RoomCode)).Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB);

        // Advance to 5000ms (with heartbeats) and solve Room A so its tick hits slow CompleteRoundAsync
        time.Advance(TimeSpan.FromSeconds(5));
        await engine.SyncPlaybackTimeAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA, 5000);
        await engine.SyncPlaybackTimeAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB, 5000);
        await engine.SubmitGuessAsync(roomA.RoomCode, playerSidA, roundIdA, "Midnight Skyline", connectionId: "conn-pa");
        await engine.SubmitGuessAsync(roomA.RoomCode, playerSidA, roundIdA, "Sample Quartet", connectionId: "conn-pa");

        // Run ProcessTickAsync concurrently: Room A blocks inside CompleteRoundAsync, yet Room B still receives RevealCharacters!
        Task tickTask = engine.ProcessTickAsync();
        await roomAEnteredComplete.Task.WaitAsync(TimeSpan.FromSeconds(5));

        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline &&
               !hub.GetByMethod("RevealCharacters").Any(b => (Guid)b.Args[0]! == roundIdB))
        {
            await Task.Delay(5);
        }

        Assert.Contains(hub.GetByMethod("RevealCharacters"), b => (Guid)b.Args[0]! == roundIdB);
        Assert.False(tickTask.IsCompleted); // Room A is still blocked!

        // Release Room A -> tick finishes cleanly
        releaseRoomAComplete.SetResult(true);
        await tickTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(hub.GetByMethod("RoundEnded"), b => (Guid)b.Args[0]! == roundIdA);
    }

    [Fact]
    public async Task ProcessTickAsync_ExceptionInOneRoom_IsIsolatedFromOtherRooms()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore baseStore = new(
        [
            new SelectedTrack(
                Guid.Parse("55555555-5555-4555-8555-555555555555"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/55555555-5555-4555-8555-555555555555",
                0,
                30000)
        ]);

        string failingRoomCode = string.Empty;
        InterceptingRoomStateStore store = new(
            baseStore,
            onCompleteRound: (code, roundId, endedAtUtc, ct) =>
                string.Equals(code, failingRoomCode, StringComparison.Ordinal)
                    ? Task.FromException(new InvalidOperationException("Simulated DB failure"))
                    : baseStore.CompleteRoundAsync(code, roundId, endedAtUtc, ct));

        FakeHubContext hub = new();
        RoomEngineService engine = new(
            directory,
            store,
            new RecordingSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-iso");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto roomA = await engine.CreateRoomAsync(hostId, "Host A", 5, "conn-a");
        CreateRoomResultDto roomB = await engine.CreateRoomAsync(hostId, "Host B", 5, "conn-b");
        failingRoomCode = roomA.RoomCode;

        string playerA = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(roomA.RoomCode, playerA, null, "Player A", "conn-pa");

        await engine.StartNextRoundAsync(roomA.RoomCode, hostId, roomA.HostToken);
        Guid roundIdA = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomA.RoomCode)).Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA);

        await engine.StartNextRoundAsync(roomB.RoomCode, hostId, roomB.HostToken);
        Guid roundIdB = (Guid)hub.GetByMethod("LoadTrack").Single(b => b.Target == GameGroupNames.HostGroup(roomB.RoomCode)).Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB);

        time.Advance(TimeSpan.FromSeconds(5));
        await engine.SyncPlaybackTimeAsync(roomA.RoomCode, hostId, roomA.HostToken, roundIdA, 5000);
        await engine.SyncPlaybackTimeAsync(roomB.RoomCode, hostId, roomB.HostToken, roundIdB, 5000);
        await engine.SubmitGuessAsync(roomA.RoomCode, playerA, roundIdA, "Midnight Skyline", connectionId: "conn-pa");
        await engine.SubmitGuessAsync(roomA.RoomCode, playerA, roundIdA, "Sample Quartet", connectionId: "conn-pa");

        await engine.ProcessTickAsync();

        Assert.Contains(hub.GetByMethod("RevealCharacters"), b => (Guid)b.Args[0]! == roundIdB);
    }

    [Fact]
    public async Task RoomTickHostedService_SlowHeartbeatSweep_DoesNotBlockTickLoop()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore baseStore = new(
        [
            new SelectedTrack(
                Guid.Parse("66666666-6666-4666-8666-666666666666"),
                "Midnight Skyline",
                "Midnight Skyline",
                "Sample Quartet",
                null,
                "local",
                "/media/66666666-6666-4666-8666-666666666666",
                0,
                30000)
        ]);

        TaskCompletionSource<bool> heartbeatEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseHeartbeat = new(TaskCreationOptions.RunContinuationsAsynchronously);

        InterceptingRoomStateStore store = new(
            baseStore,
            onClaimAbandoned: async (_, _, ct) =>
            {
                heartbeatEntered.TrySetResult(true);
                await releaseHeartbeat.Task.WaitAsync(ct);
                return Array.Empty<RecoveredRoomRecord>();
            });

        FakeHubContext hub = new();
        RoomEngineService engine = new(
            directory,
            store,
            new RecordingSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-hosted");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

        // Keep host heartbeat fresh at 4500ms so advancing to 5500ms & 7500ms stays well inside 6000ms window
        time.Advance(TimeSpan.FromMilliseconds(4500));
        await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 4500);

        using RoomTickHostedService hostedService = new(
            engine,
            NullLogger<RoomTickHostedService>.Instance,
            time,
            TimeSpan.FromMilliseconds(15),
            TimeSpan.FromSeconds(5));

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        await hostedService.StartAsync(cts.Token);

        try
        {
            // Heartbeat loop is now actively blocked inside ClaimAbandonedActiveRoomsAsync
            await heartbeatEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(releaseHeartbeat.Task.IsCompleted);

            // Advance time twice and observe multiple RevealCharacters ticks execute while heartbeat remains blocked
            time.Advance(TimeSpan.FromMilliseconds(1000)); // 5500ms
            await WaitUntilAsync(() => hub.GetByMethod("RevealCharacters").Count >= 1, TimeSpan.FromSeconds(3));
            int countAfterFirstTick = hub.GetByMethod("RevealCharacters").Count;

            time.Advance(TimeSpan.FromMilliseconds(2000)); // 7500ms
            await WaitUntilAsync(() => hub.GetByMethod("RevealCharacters").Count > countAfterFirstTick, TimeSpan.FromSeconds(3));

            Assert.True(hub.GetByMethod("RevealCharacters").Count > countAfterFirstTick);
            Assert.False(releaseHeartbeat.Task.IsCompleted);
        }
        finally
        {
            releaseHeartbeat.TrySetResult(true);
            await hostedService.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AutoAdvance_DisabledByDefault_NeverLeavesRoundSummaryAutomatically()
    {
        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");
        string sid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
        await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
        await engine.ProcessTickAsync();

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Assert.False(state!.AutoAdvanceEnabled);
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        time.Advance(TimeSpan.FromSeconds(60));
        await engine.ProcessTickAsync();

        Assert.Equal(RoomStatus.RoundSummary, state.Status);
        Assert.Single(hub.GetByMethod("LoadTrack"));
        Assert.Empty(hub.GetByMethod("GameEnded"));
    }

    [Fact]
    public async Task AutoAdvance_Enabled_ClampsDuration_AdvancesRounds_AndFinishesGameOnFinalRound()
    {
        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(
            hostId,
            "Host",
            totalRounds: 5,
            connectionId: "conn-host",
            autoAdvance: true,
            summaryDurationMs: 1000); // clamped to MinSummaryDurationMs (3000ms)

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Assert.True(state!.AutoAdvanceEnabled);
        Assert.Equal(RoomRuntimeState.MinSummaryDurationMs, state.SummaryDurationMs);

        string sid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

        // Round 1 -> RoundSummary
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid round1 = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round1);
        await engine.SubmitGuessAsync(room.RoomCode, sid, round1, "Midnight Skyline", connectionId: "conn-p1");
        await engine.SubmitGuessAsync(room.RoomCode, sid, round1, "Sample Quartet", connectionId: "conn-p1");
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // Before 3000ms -> stays in RoundSummary
        time.Advance(TimeSpan.FromMilliseconds(2500));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // At 3000ms -> auto-advances to Round 2 (Buffering + LoadTrack)
        time.Advance(TimeSpan.FromMilliseconds(500));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentRoundNumber);
        Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

        // Toggle auto-advance OFF -> Round 2 RoundSummary does NOT auto-advance
        await engine.SetAutoAdvanceAsync(room.RoomCode, hostId, room.HostToken, enabled: false, summaryDurationMs: 5000);
        Guid round2 = (Guid)hub.GetByMethod("LoadTrack")[1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round2);
        await engine.SubmitGuessAsync(room.RoomCode, sid, round2, "Midnight Skyline", connectionId: "conn-p1");
        await engine.SubmitGuessAsync(room.RoomCode, sid, round2, "Sample Quartet", connectionId: "conn-p1");
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        time.Advance(TimeSpan.FromSeconds(15));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);
        Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

        // Re-enable auto-advance with over-max duration (50000ms -> clamped to 30000ms) and play through Round 5
        await engine.SetAutoAdvanceAsync(room.RoomCode, hostId, room.HostToken, enabled: true, summaryDurationMs: 50000);
        Assert.Equal(RoomRuntimeState.MaxSummaryDurationMs, state.SummaryDurationMs);

        // Toggling enabled=true while already in RoundSummary triggers after 30000ms -> Round 3
        time.Advance(TimeSpan.FromMilliseconds(30000));
        await engine.ProcessTickAsync();
        Assert.Equal(3, state.CurrentRoundNumber);

        for (int r = 3; r <= 5; r++)
        {
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            await engine.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
            await engine.ProcessTickAsync();

            if (r < 5)
            {
                Assert.Equal(RoomStatus.RoundSummary, state.Status);
                time.Advance(TimeSpan.FromMilliseconds(30000));
                await engine.ProcessTickAsync();
                Assert.Equal(RoomStatus.Buffering, state.Status);
                Assert.Equal(r + 1, state.CurrentRoundNumber);
            }
            else
            {
                Assert.Equal(RoomStatus.Finished, state.Status);
            }
        }

        RecordedBroadcast gameEnded = Assert.Single(hub.GetByMethod("GameEnded"));
        Assert.Equal(5, gameEnded.Args[0]);
    }

    [Fact]
    public async Task AutoAdvance_ManualStartNextRound_CancelsPendingAutoAdvanceWithoutDoubleStart()
    {
        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) =
            CreateEngine();

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(
            hostId,
            "Host",
            totalRounds: 5,
            connectionId: "conn-host",
            autoAdvance: true,
            summaryDurationMs: 5000);

        string sid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player", "conn-p1");

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid round1 = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, round1);
        await engine.SubmitGuessAsync(room.RoomCode, sid, round1, "Midnight Skyline", connectionId: "conn-p1");
        await engine.SubmitGuessAsync(room.RoomCode, sid, round1, "Sample Quartet", connectionId: "conn-p1");
        await engine.ProcessTickAsync();

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(RoomStatus.RoundSummary, state!.Status);

        // Host manually advances at 4000ms (before 5000ms auto-advance fires)
        time.Advance(TimeSpan.FromMilliseconds(4000));
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentRoundNumber);
        Assert.Null(state.RoundSummaryEnteredAtUtc);
        Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);

        // Advance past original 5000ms mark -> tick does NOT double-start Round 3
        time.Advance(TimeSpan.FromMilliseconds(5000));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentRoundNumber);
        Assert.Equal(2, hub.GetByMethod("LoadTrack").Count);
    }

    [Fact]
    public async Task ImmediateRestartRecovery_HydratesColdShellEvenWhenHostReconnectsBeforeFirstHeartbeatSweep()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        Guid hostUserId = Guid.NewGuid();
        Guid trackId = Guid.NewGuid();
        string roomCode = "RUSH01";
        string hostTokenHash = SecurityGuards.HashHostToken(SecurityGuards.GenerateHostToken());
        Guid roundId = Guid.NewGuid();
        string p1Sid = Guid.NewGuid().ToString("D");

        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, 'sub-rush', 'host@rush.test', 'Host Rush');

                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', 'Golden Hour Drive', 'Golden Hour Drive', 'The Neon Pines', '/media/rush1', 0, 60000, true);

                -- Same owner_instance_id and brand-new heartbeat_utc (< 5s stale!) simulating immediate container restart
                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, current_round_number, total_rounds, owner_instance_id, heartbeat_utc)
                VALUES (@RoomCode, @UserId, 'Host Rush', @HostTokenHash, 'Playing', 1, 10, 'same-container-id', now());

                INSERT INTO rounds (round_id, room_code, round_number, track_id, reveal_seed, started_at_utc, paused_duration_ms, drift_adjustment_ms, last_known_audio_offset_ms)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, 999, now() - interval '10 seconds', 0, 0, 10000);

                INSERT INTO room_players (room_code, player_session_id, display_name, total_score, is_connected)
                VALUES (@RoomCode, @P1Sid, 'Fast Rejoiner', 450, true);

                INSERT INTO round_results (round_id, room_code, round_number, track_id, player_session_id, solve_target, points_awarded, solve_time_ms)
                VALUES (@RoundId, @RoomCode, 1, @TrackId, @P1Sid, 'artist', 450, 10000);
                """,
                new { UserId = hostUserId, TrackId = trackId, RoomCode = roomCode, HostTokenHash = hostTokenHash, RoundId = roundId, P1Sid = p1Sid });
        }

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        RoomEngineService restartedEngine = new(
            directory,
            stateStore,
            new RecordingSolveEventSink(),
            new FakeHubContext(),
            NullLogger<RoomEngineService>.Instance,
            TimeProvider.System,
            "same-container-id");

        // Host calls RecoverHostToken BEFORE ProcessHeartbeatAndRecoveryAsync runs -> creates hollow shell
        (CreateRoomResultDto creds, RoomSyncSnapshotDto earlySnap) = await restartedEngine.RecoverHostTokenAsync(roomCode, hostUserId, "conn-host-rush");
        Assert.Null(earlySnap.CurrentRoundId);

        // First startup recovery sweep claims same-container-id immediately AND hydrates the hollow shell!
        await restartedEngine.ProcessHeartbeatAndRecoveryAsync();

        Assert.True(restartedEngine.TryGetRoom(roomCode, out RoomRuntimeState? hydrated));
        Assert.NotNull(hydrated!.CurrentRound);
        Assert.Equal(roundId, hydrated.CurrentRound.RoundId);
        Assert.True(hydrated.SolvedArtistPlayers.ContainsKey(p1Sid));

        // Subsequent SyncPlaybackTime with the recovered token & roundId succeeds cleanly
        await restartedEngine.SyncPlaybackTimeAsync(roomCode, hostUserId, creds.HostToken, roundId, 11000);
    }

    [Fact]
    public async Task JoinRoomAsPlayerAsync_RejectsDuplicateUsernameCaseInsensitivelyInMemory()
    {
        (RoomEngineService engine, _, _, _, _) = CreateEngine();
        CreateRoomResultDto room = await engine.CreateRoomAsync(Guid.NewGuid(), "Host", 5, "conn-host");

        string sid1 = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string sid2 = Guid.NewGuid().ToString("D").ToLowerInvariant();

        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "SynthOtter", "conn-1");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, sid1, null, "SynthOtter", "conn-1b");

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "synthotter", "conn-2"));
        Assert.Contains("already taken", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetRoomPlayersPageAsync_ReturnsAllInMemoryPlayersPaginatedWithoutCap()
    {
        (RoomEngineService engine, _, _, _, _) = CreateEngine();
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(hostId, "Host", 5, "conn-host");

        for (int i = 1; i <= 20; i++)
        {
            await engine.JoinRoomAsPlayerAsync(
                room.RoomCode,
                Guid.NewGuid().ToString("D").ToLowerInvariant(),
                null,
                $"RoomPlayer_{i:D2}",
                $"conn-p-{i}");
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.GetRoomPlayersPageAsync(room.RoomCode, Guid.NewGuid(), page: 1, pageSize: 10));

        RoomPlayersPageDto p1 = await engine.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 1, pageSize: 10);
        RoomPlayersPageDto p2 = await engine.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 2, pageSize: 10);

        Assert.Equal(20, p1.TotalCount);
        Assert.Equal(2, p1.TotalPages);
        Assert.Equal(10, p1.Players.Count);
        Assert.Equal(10, p2.Players.Count);
        Assert.Equal(20, p1.Players.Concat(p2.Players).Select(p => p.PlayerId).Distinct().Count());

        // Disconnect 11 players so connected roster shrinks from 20 -> 9 (2 pages -> 1 page) and page 2 clamps to 1
        for (int i = 10; i <= 20; i++)
        {
            await engine.HandleDisconnectAsync($"conn-p-{i}");
        }

        RoomPlayersPageDto afterDisconnect = await engine.GetRoomPlayersPageAsync(room.RoomCode, hostId, page: 2, pageSize: 10);
        Assert.Equal(9, afterDisconnect.TotalCount);
        Assert.Equal(1, afterDisconnect.TotalPages);
        Assert.Equal(1, afterDisconnect.Page);
        Assert.Equal(9, afterDisconnect.Players.Count);
    }

    [Fact]
    public async Task RoundsAndSongsHierarchy_PlaysMultipleSongsPerRound_TransitionsSongRoundAndFinished_AndEmitsDualScoreboards()
    {
        SelectedTrack[] catalogTracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song One", "Song One", "Artist One", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Two", "Song Two", "Artist Two", null, "local", "/media/2", 0, 30000),
            new(Guid.Parse("33333333-3333-4333-8333-333333333333"), "Song Three", "Song Three", "Artist Three", null, "local", "/media/3", 0, 30000),
            new(Guid.Parse("44444444-4444-4444-8444-444444444444"), "Song Four", "Song Four", "Artist Four", null, "local", "/media/4", 0, 30000),
        ];

        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) = CreateEngine(catalogTracks);
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(
            hostId,
            "Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "Alice", "conn-alice");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, bobSid, null, "Bob", "conn-bob");

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Dictionary<Guid, SelectedTrack> tracksById = catalogTracks.ToDictionary(t => t.TrackId);
        List<RoomStatus> observedStatuses = [];

        for (int step = 1; step <= 4; step++)
        {
            if (step % 2 == 1)
            {
                await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
            }
            else
            {
                await engine.StartNextSongAsync(room.RoomCode, hostId, room.HostToken);
            }

            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
            await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            SongContextDto context = Assert.IsType<SongContextDto>(hub.GetByMethod("SongContextUpdated")[^1].Args[0]);
            Assert.Equal(step <= 2 ? 1 : 2, context.GameRoundNumber);
            Assert.Equal(2, context.TotalGameRounds);
            Assert.Equal(step % 2 == 1 ? 1 : 2, context.SongNumber);
            Assert.Equal(2, context.EffectiveSongsInRound);

            SelectedTrack activeTrack = tracksById[state!.CurrentRound!.TrackId];
            await engine.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, activeTrack.CleanTitle, connectionId: "conn-alice");
            await engine.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, activeTrack.ArtistName, connectionId: "conn-alice");
            time.Advance(TimeSpan.FromSeconds(5));
            await engine.SubmitGuessAsync(room.RoomCode, bobSid, roundId, activeTrack.CleanTitle, connectionId: "conn-bob");
            await engine.SubmitGuessAsync(room.RoomCode, bobSid, roundId, activeTrack.ArtistName, connectionId: "conn-bob");
            await engine.ProcessTickAsync();

            observedStatuses.Add(state.Status);
            SummaryDetailsDto summary = Assert.IsType<SummaryDetailsDto>(hub.GetByMethod("StageSummaryUpdated")[^1].Args[0]);
            Assert.True(MeasureJsonBytes(summary) < 4096);
            Assert.Equal(2, summary.PrimaryTop.Count);
            Assert.Equal(2, summary.SecondaryTop.Count);

            if (step is 1 or 3)
            {
                Assert.Equal(RoomStatus.SongSummary, state.Status);
                Assert.Equal(SummaryKind.Song, summary.SummaryKind);
            }
            else if (step == 2)
            {
                Assert.Equal(RoomStatus.RoundSummary, state.Status);
                Assert.Equal(SummaryKind.Round, summary.SummaryKind);
            }
            else
            {
                Assert.Equal(RoomStatus.Finished, state.Status);
                Assert.Equal(SummaryKind.Game, summary.SummaryKind);
            }
        }

        Assert.Equal([RoomStatus.SongSummary, RoomStatus.RoundSummary, RoomStatus.SongSummary, RoomStatus.Finished], observedStatuses);
        Assert.Single(hub.GetByMethod("GameEnded"));
        Assert.True(state!.PlayersBySessionId[aliceSid].TotalScore > state.PlayersBySessionId[bobSid].TotalScore);
    }

    [Fact]
    public async Task RelativeScoringMode_NormalizesEachCompletedRoundToOneThousandGamePoints_IncludingTies()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Track Alpha", "Track Alpha", "Band Alpha", null, "local", "/media/a", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Track Beta", "Track Beta", "Band Beta", null, "local", "/media/b", 0, 30000),
        ];

        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) = CreateEngine(tracks);
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(
            hostId,
            "Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Relative);

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        string carolSid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "Alice", "conn-a");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, bobSid, null, "Bob", "conn-b");
        await engine.JoinRoomAsPlayerAsync(room.RoomCode, carolSid, null, "Carol", "conn-c");

        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));
        Dictionary<Guid, SelectedTrack> byId = tracks.ToDictionary(t => t.TrackId);

        // Round 1: Alice solves at 0s (1000 round pts -> 1000 game pts), Bob at ~17.6s (500 round pts -> 500 game pts), Carol misses (0 pts)
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        SelectedTrack t1 = byId[state!.CurrentRound!.TrackId];
        await engine.SubmitGuessAsync(room.RoomCode, aliceSid, r1, t1.CleanTitle, connectionId: "conn-a");
        await engine.SubmitGuessAsync(room.RoomCode, aliceSid, r1, t1.ArtistName, connectionId: "conn-a");
        time.Advance(TimeSpan.FromMilliseconds(17647));
        await engine.SubmitGuessAsync(room.RoomCode, bobSid, r1, t1.CleanTitle, connectionId: "conn-b");
        await engine.SubmitGuessAsync(room.RoomCode, bobSid, r1, t1.ArtistName, connectionId: "conn-b");
        for (int s = 5; s <= 15; s += 5)
        {
            time.Advance(TimeSpan.FromSeconds(5));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r1, 17647 + s * 1000);
        }
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);
        Assert.Equal(1000, state.PlayersBySessionId[aliceSid].TotalScore);
        int bobAfterR1 = state.PlayersBySessionId[bobSid].TotalScore;
        int expectedBobR1Game = ScoreCalculator.CalculateRelativeGameScore(state.PlayersBySessionId[bobSid].RoundScoresByRound[1], 1000);
        Assert.Equal(expectedBobR1Game, bobAfterR1);
        Assert.Equal(0, state.PlayersBySessionId[carolSid].TotalScore);

        // Round 2: Bob and Carol tie for 1st at 0s -> BOTH earn 1000 game pts!
        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r2 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r2);
        SelectedTrack t2 = byId[state.CurrentRound!.TrackId];
        await engine.SubmitGuessAsync(room.RoomCode, bobSid, r2, t2.CleanTitle, connectionId: "conn-b");
        await engine.SubmitGuessAsync(room.RoomCode, bobSid, r2, t2.ArtistName, connectionId: "conn-b");
        await engine.SubmitGuessAsync(room.RoomCode, carolSid, r2, t2.CleanTitle, connectionId: "conn-c");
        await engine.SubmitGuessAsync(room.RoomCode, carolSid, r2, t2.ArtistName, connectionId: "conn-c");
        for (int s = 5; s <= 30; s += 5)
        {
            time.Advance(TimeSpan.FromSeconds(5));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r2, s * 1000);
        }
        await engine.ProcessTickAsync();

        Assert.Equal(RoomStatus.Finished, state.Status);
        Assert.Equal(1000, state.PlayersBySessionId[aliceSid].TotalScore);
        Assert.Equal(expectedBobR1Game + 1000, state.PlayersBySessionId[bobSid].TotalScore);
        Assert.Equal(1000, state.PlayersBySessionId[carolSid].TotalScore);
    }

    [Fact]
    public async Task AutoAdvance_HoldsDuringBottomUpReveal_UntilHoldExpiresOrHostCompletesReveal_AndReturnsUncappedScoreboards()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) = CreateEngine(tracks);
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto room = await engine.CreateRoomAsync(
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
            await engine.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
        }

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        // Let the round timer expire to enter SongSummary (keeping host audio heartbeat alive every 5s)
        for (int s = 5; s <= 30; s += 5)
        {
            time.Advance(TimeSpan.FromSeconds(5));
            await engine.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, r1, s * 1000);
        }
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state!.Status);

        // Broadcast stays capped at 10 per board (< 4 KB PostgreSignalR budget) while GetRoomScoreboardsAsync returns all 23!
        SummaryDetailsDto summary = Assert.IsType<SummaryDetailsDto>(hub.GetByMethod("StageSummaryUpdated")[^1].Args[0]);
        Assert.Equal(23, summary.TotalPlayerCount);
        Assert.Equal(GameGroupNames.MaxSummaryPreviewEntries, summary.PrimaryTop.Count);
        Assert.Equal(GameGroupNames.MaxSummaryPreviewEntries, summary.SecondaryTop.Count);
        Assert.True(MeasureJsonBytes(summary) < 4096);

        RoomScoreboardsDto fullBoards = await engine.GetRoomScoreboardsAsync(room.RoomCode);
        Assert.Equal(23, fullBoards.PrimaryLeaderboard.Count);
        Assert.Equal(23, fullBoards.SecondaryLeaderboard.Count);

        // With 23 players, reveal hold = (4 + 5) * 1.5s = 13.5s -> 10s > 3s summaryDurationMs must STILL hold!
        time.Advance(TimeSpan.FromSeconds(10));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        // Host clicks Reveal All -> broadcasts ScoreboardRevealCompleted + holds SummaryDurationMs so #1 stays visible before advancing!
        await engine.CompleteScoreboardRevealAsync(room.RoomCode, hostId, room.HostToken);
        Assert.Single(hub.GetByMethod("ScoreboardRevealCompleted"));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        time.Advance(TimeSpan.FromMilliseconds(RoomRuntimeState.MinSummaryDurationMs));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentSongNumber);
    }

    [Fact]
    public async Task AutoAdvance_WaitsForFullBottomUpRevealPlusSummaryHold_BeforeAdvancing()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) = CreateEngine(tracks);
        Guid hostId = Guid.NewGuid();
        const int summaryDurationMs = 5000;
        CreateRoomResultDto room = await engine.CreateRoomAsync(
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
            await engine.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
        }

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        // Finish Song 1 -> enters SongSummary
        await engine.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.Equal(RoomStatus.SongSummary, state!.Status);

        // 12 players => 7 reveal steps => 6 * 1500ms = 9000ms reveal lead time + 5000ms hold = 14000ms total.
        Assert.Equal(9000, ScoreCalculator.ComputeScoreboardRevealHoldMs(12));

        // At 9s (right when full board finishes revealing): STILL holding for summaryDurationMs
        time.Advance(TimeSpan.FromSeconds(9));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        // At 13s (4s of 5s post-reveal hold elapsed): STILL holding
        time.Advance(TimeSpan.FromSeconds(4));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        // At 14s (full 9s reveal + 5s summary hold elapsed): auto-advances to Song 2
        time.Advance(TimeSpan.FromSeconds(1));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentSongNumber);
    }

    [Fact]
    public async Task AutoAdvance_StartsHoldCountdownOnlyAfterStageReportsRevealCompleted()
    {
        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Song Alpha", "Song Alpha", "Band Alpha", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "Song Beta", "Song Beta", "Band Beta", null, "local", "/media/2", 0, 30000),
        ];

        (RoomEngineService engine, FakeHubContext hub, _, _, ManualTimeProvider time) = CreateEngine(tracks);
        Guid hostId = Guid.NewGuid();
        const int summaryDurationMs = 5000;
        CreateRoomResultDto room = await engine.CreateRoomAsync(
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

        DisplayTokenResultDto display = await engine.GetDisplayTokenAsync(room.RoomCode, hostId, room.HostToken);
        await engine.JoinRoomAsDisplayAsync(room.RoomCode, display.DisplayToken, "conn-stage");
        for (int i = 1; i <= 12; i++)
        {
            await engine.JoinRoomAsPlayerAsync(room.RoomCode, Guid.NewGuid().ToString("D"), null, $"Player_{i:D2}", $"conn-{i}");
        }

        await engine.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.True(engine.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        await engine.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.Equal(RoomStatus.SongSummary, state!.Status);

        // Even after 20s (> fallback reveal estimate + hold), Stage is connected and has not said "I'm done" yet -> STILL holds!
        time.Advance(TimeSpan.FromSeconds(20));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);
        Assert.False(state.ScoreboardRevealCompleted);

        // Stage reports reveal finished -> broadcasts ScoreboardRevealCompleted so Host grays out Reveal All & starts hold countdown
        await engine.NotifyStageRevealCompletedAsync(room.RoomCode, display.DisplayToken);
        Assert.True(state.ScoreboardRevealCompleted);
        Assert.Single(hub.GetByMethod("ScoreboardRevealCompleted"));

        // Holding for summaryDurationMs (4s < 5s -> STILL SongSummary)
        time.Advance(TimeSpan.FromSeconds(4));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        // 5s hold elapsed since Stage finished revealing -> advances cleanly to Song 2
        time.Advance(TimeSpan.FromSeconds(1));
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.Buffering, state.Status);
        Assert.Equal(2, state.CurrentSongNumber);
    }

    [Fact]
    public async Task PostgresHierarchyAndRecovery_PersistsRoundPlansPerRoundScoresAndRecoversState()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid t1 = Guid.NewGuid();
        Guid t2 = Guid.NewGuid();
        Guid t3 = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES
                (@t1, 'local', 'PG Song One', 'PG Song One', 'PG Band One', '/media/pg1', 0, 30000, true),
                (@t2, 'local', 'PG Song Two', 'PG Song Two', 'PG Band Two', '/media/pg2', 0, 30000, true),
                (@t3, 'local', 'PG Song Three', 'PG Song Three', 'PG Band Three', '/media/pg3', 0, 30000, true);
            """, new { t1, t2, t3 });

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 2, 18, 0, 0, TimeSpan.Zero));
        FakeHubContext hub1 = new();
        RoomEngineService node1 = new(directory, stateStore, new RecordingSolveEventSink(), hub1, NullLogger<RoomEngineService>.Instance, time, "pg-node-1");

        Guid hostId = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@hostId, @sub, @email, 'PG Host');
            """, new { hostId, sub = $"pg-sub-{hostId:N}", email = $"pg-{hostId:N}@musically.test" });

        CreateRoomHierarchyOptions hierarchy = new(
            SongsPerRound: 2,
            ScoringMode: ScoringMode.Relative,
            RoundPlans:
            [
                new RoomRoundPlanSpec(1, "local", "pl-1", "90s Rock", 2, 2, false, [t1, t2]),
                new RoomRoundPlanSpec(2, "local", "pl-2", "2000s Pop", 2, 1, true, [t3]),
            ]);

        CreateRoomResultDto room = await directory.CreateRoomAsync(
            hostId,
            "PG Host",
            totalRounds: 2,
            ownerInstanceId: "pg-node-1",
            providerType: "local",
            externalPlaylistId: "pl-1",
            playlistTrackIds: [t1, t2],
            hierarchyOptions: hierarchy);

        await node1.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-1");
        string aliceSid = Guid.NewGuid().ToString("D");
        await node1.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "AlicePG", "conn-alice");

        // Play Round 1 (2 songs) on Node 1 -> completes Round 1 & persists game_round_player_scores
        for (int s = 1; s <= 2; s++)
        {
            await node1.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
            await node1.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            Assert.True(node1.TryGetRoom(room.RoomCode, out RoomRuntimeState? s1));
            string title = s1!.CurrentRound!.CleanTitle;
            string artist = s1.CurrentRound.ArtistName;
            await node1.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, title, connectionId: "conn-alice");
            await node1.SubmitGuessAsync(room.RoomCode, aliceSid, roundId, artist, connectionId: "conn-alice");
            await node1.ProcessTickAsync();
        }

        // Start Round 2 Song 1 on Node 1, then simulate Node 1 crash (> 6s stale heartbeat)
        await node1.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r2s1 = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
        await node1.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r2s1);
        await conn.ExecuteAsync("UPDATE rooms SET heartbeat_utc = now() - interval '10 seconds' WHERE room_code = @RoomCode;", new { room.RoomCode });

        // Node 2 claims & reconstructs full hierarchy state + round_plans + RoundScoresByRound[1]
        FakeHubContext hub2 = new();
        RoomEngineService node2 = new(directory, stateStore, new RecordingSolveEventSink(), hub2, NullLogger<RoomEngineService>.Instance, time, "pg-node-2");
        await node2.ProcessHeartbeatAndRecoveryAsync();

        Assert.True(node2.TryGetRoom(room.RoomCode, out RoomRuntimeState? recovered));
        Assert.Equal(2, recovered!.CurrentGameRoundNumber);
        Assert.Equal(1, recovered.CurrentSongNumber);
        Assert.Equal(ScoringMode.Relative, recovered.ScoringMode);
        Assert.Equal(2, recovered.RoundPlans.Count);
        Assert.True(recovered.RoundPlans[1].IsCappedToPlaylist);
        Assert.Equal(1, recovered.RoundPlans[1].EffectiveSongsCount);
        Assert.Equal(1000, recovered.PlayersBySessionId[aliceSid].TotalScore);
        Assert.True(recovered.PlayersBySessionId[aliceSid].RoundScoresByRound.ContainsKey(1));
    }

    [Fact]
    public async Task UpdateRoomOptions_EnforcesLobbyScoringModeLock_LiveEndSongEarly_RevealPresets_AndPostgresRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid t1 = Guid.NewGuid();
        Guid t2 = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES
                (@t1, 'local', 'Option Alpha', 'Option Alpha', 'Artist Alpha', '/media/opt1', 0, 30000, true),
                (@t2, 'local', 'Option Beta', 'Option Beta', 'Artist Beta', '/media/opt2', 0, 30000, true);
            """, new { t1, t2 });

        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 13, 0, 0, TimeSpan.Zero));
        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        FakeHubContext hub1 = new();
        RoomEngineService node1 = new(directory, stateStore, new RecordingSolveEventSink(), hub1, NullLogger<RoomEngineService>.Instance, time, "opt-node-1");

        Guid hostId = Guid.NewGuid();
        await conn.ExecuteAsync("""
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@hostId, @sub, @email, 'HostOptions');
            """, new { hostId, sub = $"opt-sub-{hostId:N}", email = $"opt-{hostId:N}@musically.test" });

        CreateRoomResultDto room = await node1.CreateRoomAsync(
            hostId,
            "HostOptions",
            totalRounds: 1,
            connectionId: "conn-host-opt",
            autoAdvance: false,
            summaryDurationMs: 5000,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            endSongEarlyEnabled: false,
            scoreboardRevealIntervalMs: 2000);

        // Snapshot exposes persisted room options in Lobby
        RoomSyncSnapshotDto lobbySnap = await node1.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-opt2");
        Assert.NotNull(lobbySnap.RoomOptions);
        Assert.Equal(ScoringMode.Absolute, lobbySnap.RoomOptions!.ScoringMode);
        Assert.False(lobbySnap.RoomOptions.EndSongEarlyEnabled);
        Assert.Equal(2000, lobbySnap.RoomOptions.ScoreboardRevealIntervalMs);

        // Invalid reveal speed preset rejected with ArgumentException
        await Assert.ThrowsAsync<ArgumentException>(() =>
            node1.UpdateRoomOptionsAsync(room.RoomCode, hostId, room.HostToken, new UpdateRoomOptionsInputDto(ScoreboardRevealIntervalMs: 750)));

        // Valid Lobby update: flip ScoringMode to Relative, turn AutoAdvance ON, set reveal speed Instant (0ms)
        RoomOptionsDto lobbyUpdated = await node1.UpdateRoomOptionsAsync(
            room.RoomCode,
            hostId,
            room.HostToken,
            new UpdateRoomOptionsInputDto(
                ScoringMode: ScoringMode.Relative,
                AutoAdvanceEnabled: true,
                SummaryDurationMs: 6000,
                ScoreboardRevealIntervalMs: 0));
        Assert.Equal(ScoringMode.Relative, lobbyUpdated.ScoringMode);
        Assert.True(lobbyUpdated.AutoAdvanceEnabled);
        Assert.Equal(6000, lobbyUpdated.SummaryDurationMs);
        Assert.Equal(0, lobbyUpdated.ScoreboardRevealIntervalMs);
        Assert.Single(hub1.GetByMethod("RoomOptionsUpdated"));

        // Recompute hold for Instant preset (0ms) is 0
        Assert.Equal(0, ScoreCalculator.ComputeScoreboardRevealHoldMs(15, 0));

        string aliceSid = Guid.NewGuid().ToString("D");
        await node1.JoinRoomAsPlayerAsync(room.RoomCode, aliceSid, null, "AliceOpt", "conn-alice-opt");

        // Start Song 1 (with EndSongEarlyEnabled == false)
        await node1.StartNextRoundAsync(room.RoomCode, hostId, room.HostToken);
        Guid r1 = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
        await node1.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
        Assert.True(node1.TryGetRoom(room.RoomCode, out RoomRuntimeState? state));

        // Changing ScoringMode after game started MUST throw InvalidOperationException
        InvalidOperationException lockEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            node1.UpdateRoomOptionsAsync(room.RoomCode, hostId, room.HostToken, new UpdateRoomOptionsInputDto(ScoringMode: ScoringMode.Absolute)));
        Assert.Contains("Scoring mode", lockEx.Message);
        Assert.Equal(ScoringMode.Relative, state!.ScoringMode);

        string song1Title = state!.CurrentRound!.CleanTitle;
        string song1Artist = state.CurrentRound.ArtistName;

        // Alice solves both Title & Artist while EndSongEarlyEnabled == false -> next tick keeps Playing!
        await node1.SubmitGuessAsync(room.RoomCode, aliceSid, r1, song1Title, caller: null, connectionId: "conn-alice-opt");
        await node1.SubmitGuessAsync(room.RoomCode, aliceSid, r1, song1Artist, caller: null, connectionId: "conn-alice-opt");
        await node1.ProcessTickAsync();
        Assert.Equal(RoomStatus.Playing, state.Status);

        // Host turns EndSongEarlyEnabled ON mid-song -> next tick completes Song 1 cleanly!
        await node1.UpdateRoomOptionsAsync(
            room.RoomCode,
            hostId,
            room.HostToken,
            new UpdateRoomOptionsInputDto(EndSongEarlyEnabled: true, ScoreboardRevealIntervalMs: 1000));
        await node1.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, state.Status);

        // Crash & recover from Postgres -> verify all room options survived cleanly!
        await conn.ExecuteAsync("UPDATE rooms SET heartbeat_utc = now() - interval '10 seconds' WHERE room_code = @RoomCode;", new { room.RoomCode });
        FakeHubContext hub2 = new();
        RoomEngineService node2 = new(directory, stateStore, new RecordingSolveEventSink(), hub2, NullLogger<RoomEngineService>.Instance, time, "opt-node-2");
        await node2.ProcessHeartbeatAndRecoveryAsync();

        Assert.True(node2.TryGetRoom(room.RoomCode, out RoomRuntimeState? recovered));
        Assert.Equal(ScoringMode.Relative, recovered!.ScoringMode);
        Assert.True(recovered.EndSongEarlyEnabled);
        Assert.True(recovered.AutoAdvanceEnabled);
        Assert.Equal(6000, recovered.SummaryDurationMs);
        Assert.Equal(1000, recovered.ScoreboardRevealIntervalMs);
    }

    [Fact]
    public async Task StageDisplay_TokenAuthRevocationAndZeroSpoilerIsolation_WorkEndToEnd()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 6, 20, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new();
        FakeHubContext hub = new();
        RoomEngineService engine = new(directory, stateStore, new RecordingSolveEventSink(), hub, NullLogger<RoomEngineService>.Instance, time, "node-stage-1");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await engine.CreateRoomAsync(hostId, "DJ Host", totalRounds: 2, connectionId: "conn-host");
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));

        DisplayTokenResultDto fetched = await engine.GetDisplayTokenAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(created.DisplayToken, fetched.DisplayToken);

        string aliceSid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceStage", "conn-alice");

        // Reject invalid display token
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.JoinRoomAsDisplayAsync(created.RoomCode, "wrong-token", "conn-display-bad"));

        // Valid display joins and gets zero host playback/active-song secrets
        RoomSyncSnapshotDto displayLobbySnap = await engine.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            "conn-display-1");
        Assert.Null(displayLobbySnap.HostPlaybackProvider);
        Assert.Null(displayLobbySnap.HostPlaybackUri);
        Assert.Null(displayLobbySnap.HostStartOffsetMs);
        Assert.Null(displayLobbySnap.HostActiveSong);

        RoomPlayersPageDto displayPage = await engine.GetDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10);
        Assert.Equal(1, displayPage.TotalCount);
        Assert.Equal("AliceStage", displayPage.Players[0].DisplayName);

        // Start song: LoadTrack and HostSongMetadataUpdated go ONLY to :host, never :display or :players
        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        RecordedBroadcast loadBroadcast = Assert.Single(hub.GetByMethod("LoadTrack"));
        Assert.Equal(GameGroupNames.HostGroup(created.RoomCode), loadBroadcast.Target);

        RecordedBroadcast metaBroadcast = Assert.Single(hub.GetByMethod("HostSongMetadataUpdated"));
        Assert.Equal(GameGroupNames.HostGroup(created.RoomCode), metaBroadcast.Target);
        HostActiveSongDto hostSong = Assert.IsType<HostActiveSongDto>(metaBroadcast.Args[0]);
        Assert.False(string.IsNullOrWhiteSpace(hostSong.CleanTitle));

        Guid roundId = (Guid)loadBroadcast.Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        // RoundStarted reaches :host, :display, :players
        RecordedBroadcast startedBroadcast = Assert.Single(hub.GetByMethod("RoundStarted"));
        Assert.Contains(GameGroupNames.DisplayGroup(created.RoomCode), startedBroadcast.Target);

        // Host snapshot carries HostActiveSong; Display snapshot never carries HostActiveSong or PlaybackUri
        RoomSyncSnapshotDto displayPlayingSnap = await engine.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!,
            "conn-display-2");
        Assert.Null(displayPlayingSnap.HostPlaybackUri);
        Assert.Null(displayPlayingSnap.HostActiveSong);
        Assert.Equal(RoomStatus.Playing, displayPlayingSnap.Status);

        // Disconnecting a Stage Display does NOT pause the playing room
        await engine.HandleDisconnectAsync("conn-display-2");
        time.Advance(TimeSpan.FromSeconds(4));
        await engine.ProcessTickAsync();
        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? liveState));
        Assert.Equal(RoomStatus.Playing, liveState!.Status);

        // Regenerating display token revokes active display connections & removes from DisplayGroup without interrupting gameplay
        DisplayTokenResultDto rotated = await engine.RegenerateDisplayTokenAsync(created.RoomCode, hostId, created.HostToken);
        Assert.NotEqual(created.DisplayToken, rotated.DisplayToken);
        Assert.Equal(RoomStatus.Playing, liveState.Status);

        RecordedBroadcast revokedBroadcast = Assert.Single(hub.GetByMethod("DisplayTokenRevoked"));
        Assert.Equal("client:conn-display-1", revokedBroadcast.Target);
        Assert.Contains(
            hub.GroupManager.Operations,
            op => op.Action == "Remove" &&
                  op.ConnectionId == "conn-display-1" &&
                  op.GroupName == GameGroupNames.DisplayGroup(created.RoomCode));

        // Old token rejected; new token accepted
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.JoinRoomAsDisplayAsync(created.RoomCode, created.DisplayToken!, "conn-display-old"));
        RoomSyncSnapshotDto newDisplaySnap = await engine.JoinRoomAsDisplayAsync(
            created.RoomCode,
            rotated.DisplayToken,
            "conn-display-3");
        Assert.Equal(RoomStatus.Playing, newDisplaySnap.Status);
        Assert.Null(newDisplaySnap.HostActiveSong);
    }

    [Fact]
    public async Task HostTransport_PausePlaybackAndSkipCurrentSong_TransitionsCleanly()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 6, 20, 10, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new();
        FakeHubContext hub = new();
        RoomEngineService engine = new(directory, stateStore, new RecordingSolveEventSink(), hub, NullLogger<RoomEngineService>.Instance, time, "node-transport");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await engine.CreateRoomAsync(
            hostId,
            "DJ Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        Guid song1RoundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);

        // Unauthorized host token or wrong host user rejected on Display Token & Transport RPCs
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.GetDisplayTokenAsync(created.RoomCode, Guid.NewGuid(), created.HostToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.PausePlaybackAsync(created.RoomCode, hostId, "wrong-host-token", song1RoundId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SkipCurrentSongAsync(created.RoomCode, hostId, "wrong-host-token", song1RoundId));

        // Pause transitions Playing -> Paused and broadcasts RoundPaused to :host, :display, :players
        time.Advance(TimeSpan.FromSeconds(5));
        await engine.PausePlaybackAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);
        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(RoomStatus.Paused, state!.Status);
        RecordedBroadcast paused = Assert.Single(hub.GetByMethod("RoundPaused"));
        Assert.Contains(GameGroupNames.DisplayGroup(created.RoomCode), paused.Target);
        Assert.Contains(GameGroupNames.PlayersGroup(created.RoomCode), paused.Target);

        // Pausing again while already paused throws
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.PausePlaybackAsync(created.RoomCode, hostId, created.HostToken, song1RoundId));

        // Skip from Paused advances immediately to SongSummary (more songs remain in Round 1)
        await engine.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);
        Assert.Equal(RoomStatus.SongSummary, state.Status);
        Assert.Single(hub.GetByMethod("RoundEnded"));
        Assert.Single(hub.GetByMethod("StageSummaryUpdated"));

        // Start Song 2 of Round 1 and skip directly from Buffering -> RoundSummary
        await engine.StartNextSongAsync(created.RoomCode, hostId, created.HostToken);
        Guid song2RoundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await engine.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, song2RoundId);
        Assert.Equal(RoomStatus.RoundSummary, state.Status);
    }

    [Fact]
    public void GameHub_Slice1Methods_EnforceAuthorizeOnlyOnHostMethods()
    {
        Type hubType = typeof(GameHub);
        string[] hostOnlyMethods =
        [
            nameof(GameHub.GetDisplayToken),
            nameof(GameHub.RegenerateDisplayToken),
            nameof(GameHub.PausePlayback),
            nameof(GameHub.SkipCurrentSong)
        ];
        foreach (string methodName in hostOnlyMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }

        string[] anonymousDisplayMethods =
        [
            nameof(GameHub.JoinRoomAsDisplay),
            nameof(GameHub.GetDisplayPlayersPage)
        ];
        foreach (string methodName in anonymousDisplayMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.Empty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    [Fact]
    public async Task PreMaterializedQueue_WithinRoundEditingSequentialConsumptionAndHostOnlyIsolation()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        SelectedTrack[] catalogTracks = Enumerable.Range(1, 6)
            .Select(i => new SelectedTrack(
                Guid.NewGuid(),
                $"Track Raw {i}",
                $"Track Clean {i}",
                $"Artist {i}",
                null,
                "local",
                $"/media/{i}.mp3",
                0,
                60000))
            .ToArray();

        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new(catalogTracks);
        InMemoryTrackCatalogService trackCatalog = new(stateStore);
        LocalDemoMusicProvider localProvider = new(trackCatalog);
        MusicProviderRegistry registry = new([localProvider]);
        FakeHubContext hub = new();

        using RoomEngineService engine = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-queue-1",
            registry);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await engine.CreateRoomAsync(
            hostId,
            "Queue Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        // 1. Pre-materialized queue has 2 rounds x 2 songs with zero cross-round duplicates
        RoomQueueDto initialQueue = await engine.GetUpcomingQueueAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(2, initialQueue.Rounds.Count);
        Assert.Equal(2, initialQueue.Rounds[0].Songs.Count);
        Assert.Equal(2, initialQueue.Rounds[1].Songs.Count);
        Guid[] allFourIds = initialQueue.Rounds.SelectMany(r => r.Songs.Select(s => s.TrackId)).ToArray();
        Assert.Equal(4, allFourIds.Distinct().Count());
        Assert.All(initialQueue.Rounds.SelectMany(r => r.Songs), s => Assert.Equal("upcoming", s.Status));

        // 2. Reorder within Round 1 succeeds and rejects cross-round foreign IDs
        Guid r1First = initialQueue.Rounds[0].Songs[0].TrackId;
        Guid r1Second = initialQueue.Rounds[0].Songs[1].TrackId;
        Guid r2First = initialQueue.Rounds[1].Songs[0].TrackId;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ReorderRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, [r1Second, r2First]));

        RoomQueueDto reordered = await engine.ReorderRoundQueueAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            [r1Second, r1First]);
        Assert.Equal(r1Second, reordered.Rounds[0].Songs[0].TrackId);
        Assert.Equal(r1First, reordered.Rounds[0].Songs[1].TrackId);

        // 3. Starting Round 1 Song 1 consumes exact queued track #1 (r1Second) and locks slot #1
        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(r1Second, state!.CurrentRound!.TrackId);

        RoomQueueDto duringSong1 = await engine.GetUpcomingQueueAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal("playing", duringSong1.Rounds[0].Songs[0].Status);
        Assert.Equal("upcoming", duringSong1.Rounds[0].Songs[1].Status);

        // Locked slot #1 cannot be replaced; Round 1 playlist cannot be changed once started
        Guid unusedTrackId = catalogTracks.Select(t => t.TrackId).Except(allFourIds).First();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 1, unusedTrackId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.UpdateRoundPlaylistAsync(created.RoomCode, hostId, created.HostToken, 1, "local", null, "Demo"));

        // 4. Search within Round 1 playlist excludes tracks already queued in Round 1 (6 pool - 2 queued = 4 unused)
        Assert.Equal(4, duringSong1.Rounds[0].RemainingPoolTracksCount);
        IReadOnlyList<PlaylistTrackOptionDto> searchMatches = await engine.SearchRoundPlaylistTracksAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            query: "Track Clean",
            limit: 10);
        Assert.Equal(4, searchMatches.Count);
        Assert.DoesNotContain(searchMatches, m => m.TrackId == r1Second || m.TrackId == r1First);

        // Replacing slot #2 with a track already queued in Round 1 (r1Second) is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2, r1Second));

        RoomQueueDto afterSwap = await engine.ReplaceQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            2,
            unusedTrackId);
        Assert.Equal(unusedTrackId, afterSwap.Rounds[0].Songs[1].TrackId);
        Assert.Equal(4, afterSwap.Rounds[0].RemainingPoolTracksCount);

        // 5. Add +1 song to active Round 1 (within its playlist) increases effectiveSongsCount to 3 & decrements remaining pool
        Guid sixthTrackId = catalogTracks.Select(t => t.TrackId).Except(allFourIds).Last();
        RoomQueueDto afterAdd = await engine.AddTrackToRoundQueueAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            sixthTrackId);
        Assert.Equal(3, afterAdd.Rounds[0].EffectiveSongsCount);
        Assert.Equal(3, afterAdd.Rounds[0].RemainingPoolTracksCount);
        Assert.Equal(sixthTrackId, afterAdd.Rounds[0].Songs[2].TrackId);

        // Adding a duplicate track already queued in Round 1 is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.AddTrackToRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, sixthTrackId));

        // Removing locked slot #1 is rejected; removing upcoming slot #3 shortens Round 1 back to 2 songs and frees pool track
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.RemoveQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 1));

        RoomQueueDto afterRemove = await engine.RemoveQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            1,
            3);
        Assert.Equal(2, afterRemove.Rounds[0].EffectiveSongsCount);
        Assert.Equal(4, afterRemove.Rounds[0].RemainingPoolTracksCount);

        // Removing Round 2 down to 1 song succeeds; trying to remove the final remaining song is rejected
        RoomQueueDto afterShortenR2 = await engine.RemoveQueuedTrackAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            2,
            2);
        Assert.Equal(1, afterShortenR2.Rounds[1].EffectiveSongsCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.RemoveQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 2, 1));

        // SetRoundSongCount grows Round 2 from 1 -> 4 (autofilling random non-duplicate songs), then shrinks from bottom to 2
        Guid r2KeptFirst = afterShortenR2.Rounds[1].Songs[0].TrackId;
        RoomQueueDto afterGrowR2 = await engine.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 4);
        Assert.Equal(4, afterGrowR2.Rounds[1].EffectiveSongsCount);
        Assert.Equal(4, afterGrowR2.Rounds[1].Songs.Select(s => s.TrackId).Distinct().Count());
        Assert.Equal(r2KeptFirst, afterGrowR2.Rounds[1].Songs[0].TrackId);
        Guid r2KeptSecond = afterGrowR2.Rounds[1].Songs[1].TrackId;

        RoomQueueDto afterTrimR2 = await engine.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 2);
        Assert.Equal(2, afterTrimR2.Rounds[1].EffectiveSongsCount);
        Assert.Equal(r2KeptFirst, afterTrimR2.Rounds[1].Songs[0].TrackId);
        Assert.Equal(r2KeptSecond, afterTrimR2.Rounds[1].Songs[1].TrackId);

        // Exceeding playlist pool size (6) or shrinking below 1 is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 7));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 0));

        // ShuffleRoundQueue regenerates unlocked upcoming slots in Round 1 while keeping locked slot #1 untouched
        Guid lockedSlot1BeforeShuffle = afterRemove.Rounds[0].Songs[0].TrackId;
        Guid upcomingSlot2BeforeShuffle = afterRemove.Rounds[0].Songs[1].TrackId;
        RoomQueueDto afterShuffleR1 = await engine.ShuffleRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1);
        Assert.Equal(lockedSlot1BeforeShuffle, afterShuffleR1.Rounds[0].Songs[0].TrackId);
        Assert.NotEqual(upcomingSlot2BeforeShuffle, afterShuffleR1.Rounds[0].Songs[1].TrackId);
        Assert.Equal(2, afterShuffleR1.Rounds[0].Songs.Select(s => s.TrackId).Distinct().Count());

        // Restore upcoming slot #2 to unusedTrackId for step 6 sequential playback verification
        await engine.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2, unusedTrackId);

        // Shrink Round 2 back to 1 song for step 7 playlist switch assertion
        await engine.SetRoundSongCountAsync(created.RoomCode, hostId, created.HostToken, 2, 1);

        // Foreign track not in playlist is rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.AddTrackToRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, Guid.NewGuid()));

        // 6. Skip Song 1 -> StartNextSong plays the exact swapped Song 2 (unusedTrackId)
        await engine.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, state.CurrentRound.RoundId);
        await engine.StartNextSongAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(unusedTrackId, state.CurrentRound.TrackId);

        // 7. Unstarted Round 2 playlist switch succeeds (preserves shortened 1-song configured count)
        RoomQueueDto afterPlaylistSwitch = await engine.UpdateRoundPlaylistAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            2,
            "local",
            null,
            "Fresh Demo Mix");
        Assert.Equal("Fresh Demo Mix", afterPlaylistSwitch.Rounds[1].PlaylistName);
        Assert.Single(afterPlaylistSwitch.Rounds[1].Songs);

        // 8. RoomQueueUpdated broadcasts exclusively to :host — NEVER :display or :players
        IReadOnlyList<RecordedBroadcast> queueBroadcasts = hub.GetByMethod("RoomQueueUpdated");
        Assert.NotEmpty(queueBroadcasts);
        string expectedHostGroup = GameGroupNames.HostGroup(created.RoomCode);
        Assert.All(queueBroadcasts, b =>
        {
            Assert.Equal(expectedHostGroup, b.Target);
            Assert.DoesNotContain(":display", b.Target);
            Assert.DoesNotContain(":players", b.Target);
        });
    }

    [Fact]
    public async Task PreMaterializedQueue_PersistsAndSurvivesPostgresCrashRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection seedConn = await fixture.DataSource.OpenConnectionAsync();
        Guid hostId = Guid.NewGuid();
        await seedConn.ExecuteAsync(
            """
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES (@HostId, @Sub, @Email, 'PG Queue Host');
            """,
            new { HostId = hostId, Sub = $"pg-q-sub-{hostId:N}", Email = $"pg-q-{hostId:N}@musically.test" });

        List<Guid> seededIds = [];
        for (int i = 1; i <= 5; i++)
        {
            Guid tid = Guid.NewGuid();
            seededIds.Add(tid);
            await seedConn.ExecuteAsync(
                """
                INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
                VALUES (@TrackId, 'local', @RawTitle, @CleanTitle, @ArtistName, @AudioUrl, 0, 60000, true);
                """,
                new
                {
                    TrackId = tid,
                    RawTitle = $"PG Queue Song {i}",
                    CleanTitle = $"PG Queue Song {i}",
                    ArtistName = $"PG Artist {i}",
                    AudioUrl = $"/media/{tid:D}"
                });
        }

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        PostgresTrackCatalogService trackCatalog = new(fixture.DataSource);
        MusicProviderRegistry registry = new([new LocalDemoMusicProvider(trackCatalog)]);
        FakeHubContext hub1 = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.Zero));

        string roomCode;
        string hostToken;
        Guid expectedRound2First;
        Guid expectedRound2Second;

        using (RoomEngineService nodeA = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub1,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-A",
            registry))
        {
            CreateRoomResultDto created = await nodeA.CreateRoomAsync(
                hostId,
                "PG Queue Host",
                totalRounds: 2,
                connectionId: "conn-host-a",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 2,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);
            roomCode = created.RoomCode;
            hostToken = created.HostToken;

            // Reverse Round 2's queue and start Round 1 Song 1 so room is active
            RoomQueueDto before = await nodeA.GetUpcomingQueueAsync(roomCode, hostId, hostToken);
            expectedRound2First = before.Rounds[1].Songs[1].TrackId;
            expectedRound2Second = before.Rounds[1].Songs[0].TrackId;
            await nodeA.ReorderRoundQueueAsync(roomCode, hostId, hostToken, 2, [expectedRound2First, expectedRound2Second]);

            await nodeA.StartNextRoundAsync(roomCode, hostId, hostToken);
        }

        // Simulate stale heartbeat so nodeB claims the room
        await seedConn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '30 seconds' WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });

        FakeHubContext hub2 = new();
        using RoomEngineService nodeB = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub2,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-B",
            registry);

        await nodeB.ProcessHeartbeatAndRecoveryAsync();

        RoomQueueDto recoveredQueue = await nodeB.GetUpcomingQueueAsync(roomCode, hostId, hostToken);
        Assert.Equal(2, recoveredQueue.Rounds.Count);
        Assert.Equal("playing", recoveredQueue.Rounds[0].Songs[0].Status);
        Assert.Equal(expectedRound2First, recoveredQueue.Rounds[1].Songs[0].TrackId);
        Assert.Equal(expectedRound2Second, recoveredQueue.Rounds[1].Songs[1].TrackId);
        Assert.StartsWith("PG Queue Song", recoveredQueue.Rounds[1].Songs[0].CleanTitle);
    }

    [Fact]
    public void GameHub_Slice2QueueMethods_AllEnforceAuthorize()
    {
        Type hubType = typeof(GameHub);
        string[] queueMethods =
        [
            nameof(GameHub.GetUpcomingQueue),
            nameof(GameHub.SearchRoundPlaylistTracks),
            nameof(GameHub.ReorderRoundQueue),
            nameof(GameHub.ReplaceQueuedTrack),
            nameof(GameHub.AddTrackToRoundQueue),
            nameof(GameHub.RemoveQueuedTrack),
            nameof(GameHub.SetRoundSongCount),
            nameof(GameHub.ShuffleRoundQueue),
            nameof(GameHub.UpdateRoundPlaylist)
        ];

        foreach (string methodName in queueMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    [Fact]
    public async Task Moderation_PublicIdScoreAdjustment_RecomputesRelativeAndClampsAtZeroFloor()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new();
        FakeHubContext hub = new();

        using RoomEngineService engine = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-mod-1");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await engine.CreateRoomAsync(
            hostId,
            "Mod Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Relative);

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        PlayerJoinResult aliceJoin = await engine.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceMod", "conn-alice");
        PlayerJoinResult bobJoin = await engine.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "BobMod", "conn-bob");

        // Cannot adjust scores before Round 1 starts
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.AdjustPlayerScoreAsync(created.RoomCode, hostId, created.HostToken, aliceJoin.CallerPublicPlayerId, 1, 100));

        // Play Round 1: Alice solves quickly, Bob solves later -> Alice wins 1000 Relative pts, Bob gets scaled pts
        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? state));
        Guid roundId = state!.CurrentRound!.RoundId;
        await engine.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        time.Advance(TimeSpan.FromSeconds(2));
        await engine.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-alice");
        await engine.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-alice");

        time.Advance(TimeSpan.FromSeconds(30));
        await engine.SubmitGuessAsync(created.RoomCode, bobSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-bob");
        await engine.SubmitGuessAsync(created.RoomCode, bobSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-bob");
        await engine.ProcessTickAsync();
        Assert.Equal(RoomStatus.RoundSummary, state.Status);

        // Searchable moderation roster exposes public playerId only (no playerSessionId property on DTO)
        Assert.Null(typeof(ModerationPlayerDto).GetProperty("PlayerSessionId"));
        ModerationRosterPageDto searchPage = await engine.GetModerationRosterAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            search: "alice",
            page: 1,
            pageSize: 10);
        Assert.Equal(1, searchPage.TotalCount);
        ModerationPlayerDto aliceBefore = Assert.Single(searchPage.Players);
        Assert.Equal(aliceJoin.CallerPublicPlayerId, aliceBefore.PlayerId);
        Assert.Equal(1000, aliceBefore.TotalScore);

        // Huge negative delta clamps Alice's Round 1 score to 0 floor and immediately recomputes Bob to 1000 Relative pts!
        ModerationPlayerDto aliceClamped = await engine.AdjustPlayerScoreAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            aliceJoin.CallerPublicPlayerId,
            gameRoundNumber: 1,
            deltaPoints: -9999,
            reason: "Penalty clamp test");
        Assert.Equal(0, aliceClamped.CurrentRoundScore);
        Assert.Equal(0, aliceClamped.TotalScore);

        ModerationRosterPageDto allAfterClamp = await engine.GetModerationRosterAsync(created.RoomCode, hostId, created.HostToken);
        ModerationPlayerDto bobAfterClamp = allAfterClamp.Players.Single(p => p.PlayerId == bobJoin.CallerPublicPlayerId);
        Assert.Equal(1000, bobAfterClamp.TotalScore);

        // StandingsUpdated broadcast reached Host, Display, and Players
        RecordedBroadcast standingsBroadcast = Assert.Single(hub.GetByMethod("StandingsUpdated"));
        Assert.Contains(GameGroupNames.HostGroup(created.RoomCode), standingsBroadcast.Target);
        Assert.Contains(GameGroupNames.DisplayGroup(created.RoomCode), standingsBroadcast.Target);
        Assert.Contains(GameGroupNames.PlayersGroup(created.RoomCode), standingsBroadcast.Target);

        // Positive adjustment lifts Alice back above Bob -> Alice becomes 1000 Relative pts again
        ModerationPlayerDto aliceBoosted = await engine.AdjustPlayerScoreAsync(
            created.RoomCode,
            hostId,
            created.HostToken,
            aliceJoin.CallerPublicPlayerId,
            gameRoundNumber: 1,
            deltaPoints: 2000,
            reason: "Restore");
        Assert.Equal(2000, aliceBoosted.CurrentRoundScore);
        Assert.Equal(1000, aliceBoosted.TotalScore);
    }

    [Fact]
    public async Task Moderation_KickPlayer_EvictsBlocksSessionAndUserRejoinsAndUpdatesAllSolved()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 15, 0, TimeSpan.Zero));
        InMemoryRoomDirectoryService directory = new();
        InMemoryRoomStateStore stateStore = new();
        FakeHubContext hub = new();

        using RoomEngineService engine = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-kick-1");

        Guid hostId = Guid.NewGuid();
        Guid bobUserId = Guid.NewGuid();
        CreateRoomResultDto created = await engine.CreateRoomAsync(hostId, "Kick Host", totalRounds: 2, connectionId: "conn-host");

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        await engine.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "AliceStay", "conn-alice");
        PlayerJoinResult bobJoin = await engine.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, bobUserId, "BobKick", "conn-bob");

        await engine.StartNextRoundAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(engine.TryGetRoom(created.RoomCode, out RoomRuntimeState? state));
        Guid roundId = state!.CurrentRound!.RoundId;
        await engine.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, roundId);

        // Alice solves both; Bob hasn't solved -> HaveAllActivePlayersSolved() is false
        await engine.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.CleanTitle, connectionId: "conn-alice");
        await engine.SubmitGuessAsync(created.RoomCode, aliceSid, roundId, state.CurrentRound.ArtistName, connectionId: "conn-alice");
        Assert.False(state.HaveAllActivePlayersSolved());

        // Host kicks Bob by public playerId
        await engine.KickPlayerAsync(created.RoomCode, hostId, created.HostToken, bobJoin.CallerPublicPlayerId, "Disruptive");

        // 1. KickedFromRoom emitted to Bob's connection + removed from PlayersGroup
        RecordedBroadcast kickMsg = Assert.Single(hub.GetByMethod("KickedFromRoom"));
        Assert.Equal("client:conn-bob", kickMsg.Target);
        Assert.Equal("Removed from room", kickMsg.Args[1]);
        Assert.Contains(hub.GroupManager.Operations, op =>
            op.Action == "Remove" &&
            op.ConnectionId == "conn-bob" &&
            op.GroupName == GameGroupNames.PlayersGroup(created.RoomCode));

        // 2. Immediately excluded from roster, leaderboards, and HaveAllActivePlayersSolved() becomes true!
        Assert.True(state.HaveAllActivePlayersSolved());
        ModerationRosterPageDto rosterAfter = await engine.GetModerationRosterAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(1, rosterAfter.TotalCount);
        Assert.DoesNotContain(rosterAfter.Players, p => p.PlayerId == bobJoin.CallerPublicPlayerId);

        // 3. Rejoin blocked for same sessionId AND for a brand-new sessionId using Bob's registered userId
        InvalidOperationException sidEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "BobRetry", "conn-bob-2"));
        Assert.Equal("Removed from room", sidEx.Message);

        string freshSid = Guid.NewGuid().ToString("D");
        InvalidOperationException userEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.JoinRoomAsPlayerAsync(created.RoomCode, freshSid, bobUserId, "BobAltDevice", "conn-bob-3"));
        Assert.Equal("Removed from room", userEx.Message);
    }

    [Fact]
    public async Task Moderation_ScoreAdjustmentsAndKickBlocklist_PersistAndSurvivePostgresCrashRecovery()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        Guid hostId = Guid.NewGuid();
        Guid bobUserId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO users (user_id, logto_subject, email, display_name)
            VALUES
                (@HostId, @HostSub, @HostEmail, 'PG Mod Host'),
                (@BobId, @BobSub, @BobEmail, 'PG Bob Kicked');
            """,
            new
            {
                HostId = hostId,
                HostSub = $"pg-mod-h-{hostId:N}",
                HostEmail = $"pg-mod-h-{hostId:N}@musically.test",
                BobId = bobUserId,
                BobSub = $"pg-mod-b-{bobUserId:N}",
                BobEmail = $"pg-mod-b-{bobUserId:N}@musically.test"
            });

        Guid t1 = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO tracks (track_id, provider_type, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES (@TrackId, 'local', 'PG Mod Song', 'PG Mod Song', 'PG Mod Artist', '/media/pg-mod', 0, 60000, true);
            """,
            new { TrackId = t1 });

        PostgresRoomDirectoryService directory = new(fixture.DataSource);
        PostgresRoomStateStore stateStore = new(fixture.DataSource);
        FakeHubContext hub1 = new();
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 11, 20, 0, TimeSpan.Zero));

        string roomCode;
        string hostToken;
        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        Guid alicePublicId;

        using (RoomEngineService nodeA = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub1,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-mod-pg-A"))
        {
            CreateRoomResultDto created = await nodeA.CreateRoomAsync(
                hostId,
                "PG Mod Host",
                totalRounds: 2,
                connectionId: "conn-host-pg",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 1,
                roundConfigs: null,
                scoringMode: ScoringMode.Absolute);
            roomCode = created.RoomCode;
            hostToken = created.HostToken;

            PlayerJoinResult aliceJoin = await nodeA.JoinRoomAsPlayerAsync(roomCode, aliceSid, null, "PGAlice", "conn-a");
            alicePublicId = aliceJoin.CallerPublicPlayerId;
            PlayerJoinResult bobJoin = await nodeA.JoinRoomAsPlayerAsync(roomCode, bobSid, bobUserId, "PG Bob Kicked", "conn-b");

            await nodeA.StartNextRoundAsync(roomCode, hostId, hostToken);
            Guid roundId = (Guid)hub1.GetByMethod("LoadTrack")[^1].Args[0]!;
            await nodeA.ConfirmPlaybackStartedAsync(roomCode, hostId, hostToken, roundId);

            // Adjust Alice +350 in active Round 1, and Kick Bob
            await nodeA.AdjustPlayerScoreAsync(roomCode, hostId, hostToken, alicePublicId, 1, 350, "Bonus");
            await nodeA.KickPlayerAsync(roomCode, hostId, hostToken, bobJoin.CallerPublicPlayerId, "Rule violation");
        }

        // Verify Postgres audit rows persisted cleanly
        int auditCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM room_score_adjustments WHERE room_code = @RoomCode AND delta_points = 350;",
            new { RoomCode = roomCode });
        Assert.Equal(1, auditCount);

        int kickCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM room_kicked_players WHERE room_code = @RoomCode AND user_id = @BobId;",
            new { RoomCode = roomCode, BobId = bobUserId });
        Assert.Equal(1, kickCount);

        // Simulate crash -> Node B recovers room with adjusted scores AND persisted kick blocklist
        await conn.ExecuteAsync(
            "UPDATE rooms SET heartbeat_utc = now() - interval '30 seconds' WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });

        FakeHubContext hub2 = new();
        using RoomEngineService nodeB = new(
            directory,
            stateStore,
            new NoOpSolveEventSink(),
            hub2,
            NullLogger<RoomEngineService>.Instance,
            time,
            "node-mod-pg-B");

        await nodeB.ProcessHeartbeatAndRecoveryAsync();

        ModerationRosterPageDto recoveredRoster = await nodeB.GetModerationRosterAsync(roomCode, hostId, hostToken);
        ModerationPlayerDto recoveredAlice = Assert.Single(recoveredRoster.Players);
        Assert.Equal(alicePublicId, recoveredAlice.PlayerId);
        Assert.Equal(350, recoveredAlice.TotalScore);
        Assert.Equal(350, recoveredAlice.CurrentRoundScore);

        // Bob remains blocked across node crash for both old sessionId and fresh sessionId with same userId
        InvalidOperationException ex1 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nodeB.JoinRoomAsPlayerAsync(roomCode, bobSid, null, "PG Bob Retry", "conn-b2"));
        Assert.Equal("Removed from room", ex1.Message);

        InvalidOperationException ex2 = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nodeB.JoinRoomAsPlayerAsync(roomCode, Guid.NewGuid().ToString("D"), bobUserId, "PG Bob New Browser", "conn-b3"));
        Assert.Equal("Removed from room", ex2.Message);
    }

    [Fact]
    public void GameHub_Slice3ModerationMethods_AllEnforceAuthorize()
    {
        Type hubType = typeof(GameHub);
        string[] moderationMethods =
        [
            nameof(GameHub.GetModerationRoster),
            nameof(GameHub.AdjustPlayerScore),
            nameof(GameHub.KickPlayer)
        ];

        foreach (string methodName in moderationMethods)
        {
            System.Reflection.MethodInfo? method = hubType.GetMethod(methodName);
            Assert.NotNull(method);
            Assert.NotEmpty(method!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true));
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow.Add(timeout);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for condition.");
            }

            await Task.Delay(10);
        }
    }

    private static HubConnection CreateWsConnection(WebApplicationFactory<Program> factory) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/game"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = async (wsContext, ct) =>
                {
                    Microsoft.AspNetCore.TestHost.WebSocketClient wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req => req.Headers.Origin = "https://musically.test";
                    return await wsClient.ConnectAsync(wsContext.Uri, ct);
                };
            })
            .Build();

    private static int MeasureJsonBytes<T>(T payload)
    {
        string json = JsonSerializer.Serialize(payload, SignalRJsonOptions);
        return Encoding.UTF8.GetByteCount(json);
    }
}
