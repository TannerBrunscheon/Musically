using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Gateways;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

/// <summary>
/// Real-time SignalR hub for Musically trivia rooms.
/// Intentionally has no class-level [Authorize] so anonymous Guest Players can connect freely;
/// all Host methods enforce [Authorize] individually via the Logto OIDC BFF cookie.
/// Domain validation errors are translated to <see cref="HubException"/> by <see cref="GameHubExceptionFilter"/>.
/// </summary>
public sealed partial class GameHub(
    IGrainFactory grains,
    RoomLifecycleService roomLifecycle,
    RoomMembershipService roomMembership,
    ConnectionPresenceService connectionPresence,
    StageDisplayService stageDisplay,
    RoundQueueService roundQueue,
    GameFlowService gameFlow) : Hub<IGameClient>
{
    [Authorize]
    public Task<ActiveHostRoomDto?> GetActiveHostRoom() =>
        roomLifecycle.GetActiveHostRoomAsync(RequireUserId(), Context.ConnectionAborted);

    [Authorize]
    public Task CloseOpenHostRoom(string roomCode) =>
        roomLifecycle.CloseOpenHostRoomAsync(RequireUserId(), roomCode, Context.ConnectionAborted);

    [Authorize]
    public Task<CreateRoomResultDto> CreateGameRoom(
        string hostName,
        int totalRounds = RoomDomainRules.DefaultTotalRounds,
        int songsPerRound = 5,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs = null,
        ScoringMode scoringMode = ScoringMode.Absolute,
        RoomOptionsDto? roomOptions = null,
        MatchEventSettingsDto? matchSettings = null) =>
        CreateRoomCoreAsync(
            hostName,
            totalRounds,
            songsPerRound,
            providerType,
            externalPlaylistId,
            roundConfigs,
            scoringMode,
            replaceExistingRoom: false,
            roomOptions,
            matchSettings);

    [Authorize]
    public Task<CreateRoomResultDto> ReplaceAndCreateGameRoom(
        string hostName,
        int totalRounds = RoomDomainRules.DefaultTotalRounds,
        int songsPerRound = 5,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs = null,
        ScoringMode scoringMode = ScoringMode.Absolute,
        RoomOptionsDto? roomOptions = null,
        MatchEventSettingsDto? matchSettings = null) =>
        CreateRoomCoreAsync(
            hostName,
            totalRounds,
            songsPerRound,
            providerType,
            externalPlaylistId,
            roundConfigs,
            scoringMode,
            replaceExistingRoom: true,
            roomOptions,
            matchSettings);

    private async Task<CreateRoomResultDto> CreateRoomCoreAsync(
        string hostName,
        int totalRounds,
        int songsPerRound,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode,
        bool replaceExistingRoom,
        RoomOptionsDto? roomOptions,
        MatchEventSettingsDto? matchSettings)
    {
        Guid hostUserId = RequireUserId();
        CreateRoomResultDto result = await roomLifecycle.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            Context.ConnectionId,
            autoAdvance: roomOptions?.AutoAdvanceEnabled ?? false,
            summaryDurationMs: roomOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: providerType,
            externalPlaylistId: externalPlaylistId,
            songsPerRound: songsPerRound,
            roundConfigs: roundConfigs,
            scoringMode: roomOptions?.Scoring.ScoringMode ?? scoringMode,
            cancellationToken: Context.ConnectionAborted,
            replaceExistingRoom: replaceExistingRoom,
            roomOptions: roomOptions,
            matchSettings: matchSettings,
            leagueId: matchSettings?.LeagueId,
            countsTowardStandings: matchSettings?.CountsTowardStandings ?? true);

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            RoomDomainRules.HostGroup(result.RoomCode),
            Context.ConnectionAborted);

        return result;
    }

    [Authorize]
    public async Task JoinRoomAsHost(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        RoomSyncSnapshotDto snapshot = await roomMembership.JoinRoomAsHostAsync(
            roomCode,
            hostToken,
            hostUserId,
            Context.ConnectionId,
            Context.ConnectionAborted);

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            RoomDomainRules.HostGroup(snapshot.RoomCode),
            Context.ConnectionAborted);

        await Clients.Caller.FullStateSync(snapshot);
    }

    [Authorize]
    public async Task<CreateRoomResultDto> RecoverHostToken(string roomCode)
    {
        Guid hostUserId = RequireUserId();
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto snapshot) =
            await roomMembership.RecoverHostTokenAsync(
                roomCode,
                hostUserId,
                Context.ConnectionId,
                Context.ConnectionAborted);

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            RoomDomainRules.HostGroup(snapshot.RoomCode),
            Context.ConnectionAborted);

        await Clients.Caller.FullStateSync(snapshot);
        return credentials;
    }

    public async Task JoinRoomAsPlayer(string roomCode, string playerSessionId, string displayName)
    {
        Guid? userId = TryGetUserId();
        PlayerJoinResult result = await roomMembership.JoinRoomAsPlayerAsync(
            roomCode,
            playerSessionId,
            userId,
            displayName,
            Context.ConnectionId,
            Context.ConnectionAborted);

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            RoomDomainRules.PlayersGroup(result.Snapshot.RoomCode),
            Context.ConnectionAborted);

        await Clients.Caller.FullStateSync(result.Snapshot);
        await Clients.Groups(
                RoomDomainRules.HostGroup(result.Snapshot.RoomCode),
                RoomDomainRules.DisplayGroup(result.Snapshot.RoomCode))
            .RoomRosterUpdated(result.ActivePlayerCount, result.Snapshot.TopPlayers);
    }

    public async Task JoinRoomAsDisplay(string roomCode, string displayToken)
    {
        RoomSyncSnapshotDto snapshot = await stageDisplay.JoinRoomAsDisplayAsync(
            roomCode,
            displayToken,
            Context.ConnectionId,
            Context.ConnectionAborted);

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            RoomDomainRules.DisplayGroup(snapshot.RoomCode),
            Context.ConnectionAborted);

        await Clients.Caller.FullStateSync(snapshot);
    }

    public Task<RoomPlayersPageDto> GetDisplayPlayersPage(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10) =>
        stageDisplay.GetStageDisplayPlayersPageAsync(
            roomCode,
            displayToken,
            page,
            pageSize,
            Context.ConnectionAborted);

    [Authorize]
    public Task<DisplayTokenResultDto> GetDisplayToken(string roomCode, string hostToken) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetOrRotateDisplayTokenAsync(RequireUserId(), hostToken, forceRotate: false);

    [Authorize]
    public Task<DisplayTokenResultDto> RegenerateDisplayToken(string roomCode, string hostToken) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetOrRotateDisplayTokenAsync(RequireUserId(), hostToken, forceRotate: true);

    [Authorize]
    public Task<RoomPlayersPageDto> GetRoomPlayersPage(string roomCode, int page = 1, int pageSize = 10) =>
        roomMembership.GetRoomPlayersPageAsync(
            roomCode,
            RequireUserId(),
            page,
            pageSize,
            Context.ConnectionAborted);

    [Authorize]
    public Task FinishGame(string roomCode, string hostToken) =>
        gameFlow.FinishGameAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomOptionsDto> UpdateRoomOptions(
        string roomCode,
        string hostToken,
        UpdateRoomOptionsInputDto options) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .UpdateRoomOptionsAsync(RequireUserId(), hostToken, options);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await connectionPresence.HandleDisconnectAsync(Context.ConnectionId, CancellationToken.None);
        await base.OnDisconnectedAsync(exception);
    }

    private Guid RequireUserId()
    {
        Guid? userId = TryGetUserId();
        return userId ?? throw new HubException("Authenticated user profile claim is missing.");
    }

    private Guid? TryGetUserId()
    {
        string? raw = Context.User?.FindFirstValue(MusicallyClaimTypes.UserId);
        return Guid.TryParse(raw, out Guid parsed) ? parsed : null;
    }
}
