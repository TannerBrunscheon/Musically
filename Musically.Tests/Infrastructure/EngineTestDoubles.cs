using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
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

internal sealed record RecordedBroadcast(string Target, string Method, object?[] Args);

internal sealed class RecordingGameClient(
    string target,
    ConcurrentQueue<RecordedBroadcast> log,
    Func<string, string, object?[], Task>? onBroadcastAsync = null) : IGameClient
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

    public Task SongContextUpdated(SongContextDto context)
        => Record("SongContextUpdated", context);

    public Task StageSummaryUpdated(SummaryDetailsDto summary)
        => Record("StageSummaryUpdated", summary);

    public Task StandingsUpdated(SummaryDetailsDto? summary, IReadOnlyList<PlayerSummaryDto> topPlayers)
        => Record("StandingsUpdated", summary, topPlayers);

    public Task ScoreboardStepUpdated(int revealedStepIndex, int totalRevealSteps)
        => Record("ScoreboardStepUpdated", revealedStepIndex, totalRevealSteps);

    public Task ScoreboardRevealCompleted()
        => Record("ScoreboardRevealCompleted");

    public Task StageJoinQrOverlayUpdated(bool showJoinQrOverlay)
        => Record("StageJoinQrOverlayUpdated", showJoinQrOverlay);

    public Task DisplayConnectionCountUpdated(int displayConnectionCount)
        => Record("DisplayConnectionCountUpdated", displayConnectionCount);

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

    public Task HostUpNextUpdated(HostUpNextSongDto? song)
        => Record("HostUpNextUpdated", song);

    public Task RaffleHostLedgerUpdated(RaffleHostLedgerDto ledger)
        => Record("RaffleHostLedgerUpdated", ledger);

    public Task RaffleDrawUpdated(RaffleDrawPublicDto? draw)
        => Record("RaffleDrawUpdated", draw);

    public Task RaffleTicketsAwarded(RaffleTicketAwardNotificationDto award)
        => Record("RaffleTicketsAwarded", award);

    public Task RoomQueueUpdated(RoomQueueDto queue)
        => Record("RoomQueueUpdated", queue);

    public Task KickedFromRoom(string roomCode, string reason)
        => Record("KickedFromRoom", roomCode, reason);

    public Task DisplayTokenRevoked(string roomCode)
        => Record("DisplayTokenRevoked", roomCode);

    private async Task Record(string method, params object?[] args)
    {
        if (onBroadcastAsync is not null)
        {
            await onBroadcastAsync(target, method, args);
        }

        log.Enqueue(new RecordedBroadcast(target, method, args));
    }
}

internal sealed class RecordingHubClients(
    ConcurrentQueue<RecordedBroadcast> log,
    Func<string, string, object?[], Task>? onBroadcastAsync = null) : IHubClients<IGameClient>
{
    public IGameClient All => new RecordingGameClient("all", log, onBroadcastAsync);
    public IGameClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => new RecordingGameClient("all-except", log, onBroadcastAsync);
    public IGameClient Client(string connectionId) => new RecordingGameClient($"client:{connectionId}", log, onBroadcastAsync);
    public IGameClient Clients(IReadOnlyList<string> connectionIds) => new RecordingGameClient("clients", log, onBroadcastAsync);
    public IGameClient Group(string groupName) => new RecordingGameClient(groupName, log, onBroadcastAsync);
    public IGameClient Groups(IReadOnlyList<string> groupNames) => new RecordingGameClient(string.Join(",", groupNames), log, onBroadcastAsync);
    public IGameClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => new RecordingGameClient(groupName, log, onBroadcastAsync);
    public IGameClient User(string userId) => new RecordingGameClient($"user:{userId}", log, onBroadcastAsync);
    public IGameClient Users(IReadOnlyList<string> userIds) => new RecordingGameClient("users", log, onBroadcastAsync);
}

internal sealed class RecordingGroupManager : IGroupManager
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

internal sealed class FakeHubContext : IHubContext<GameHub, IGameClient>
{
    public ConcurrentQueue<RecordedBroadcast> Broadcasts { get; } = new();
    public IHubClients<IGameClient> Clients { get; }
    public RecordingGroupManager GroupManager { get; } = new();
    public IGroupManager Groups => GroupManager;

    public FakeHubContext(Func<string, string, object?[], Task>? onBroadcastAsync = null)
    {
        Clients = new RecordingHubClients(Broadcasts, onBroadcastAsync);
    }

    public List<RecordedBroadcast> GetByMethod(string method) =>
        Broadcasts.Where(b => b.Method == method).ToList();
}

internal sealed class TestUserContext
{
    public bool IsAuthenticated { get; set; }
    public Guid UserId { get; set; } = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    public string DisplayName { get; set; } = "Integration Host";
    public bool IsAdmin { get; set; }
}

internal sealed class TestCookieAuthHandler(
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
            new Claim("sub", $"sub-{userContext.UserId:N}"),
            new Claim(MusicallyClaimTypes.UserId, userContext.UserId.ToString("D")),
            new Claim(MusicallyClaimTypes.DisplayName, userContext.DisplayName),
            new Claim(MusicallyClaimTypes.IsAdmin, userContext.IsAdmin ? "true" : "false")
        ],
        CookieAuthenticationDefaults.AuthenticationScheme);

        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme)));
    }
}
