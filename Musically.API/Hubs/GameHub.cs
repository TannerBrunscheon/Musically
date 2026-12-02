using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Musically.API.Auth;
using Musically.API.Contracts;

namespace Musically.API.Hubs;

/// <summary>
/// Real-time SignalR hub for Musically trivia rooms.
/// Intentionally has no class-level [Authorize] so anonymous Guest Players can connect freely;
/// all Host methods enforce [Authorize] individually via the Logto OIDC BFF cookie.
/// </summary>
public sealed class GameHub(IRoomDirectoryService roomDirectory) : Hub<IGameClient>
{
    private static string ResolveOwnerInstanceId() =>
        Environment.GetEnvironmentVariable("RAILWAY_REPLICA_ID") is { Length: > 0 } replicaId
            ? replicaId
            : Environment.MachineName;

    [Authorize]
    public async Task<CreateRoomResultDto> CreateRoom(
        string hostName,
        int totalRounds = 10,
        string providerType = "local",
        string? externalPlaylistId = null)
    {
        // providerType and externalPlaylistId are wired to IMusicProvider in Card 005.
        _ = providerType;
        _ = externalPlaylistId;

        Guid hostUserId = RequireUserId();
        try
        {
            CreateRoomResultDto result = await roomDirectory.CreateRoomAsync(
                hostUserId,
                hostName,
                totalRounds,
                ResolveOwnerInstanceId(),
                Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.HostGroup(result.RoomCode),
                Context.ConnectionAborted);

            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task JoinRoomAsHost(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            RoomSyncSnapshotDto snapshot = await roomDirectory.JoinRoomAsHostAsync(
                roomCode,
                hostToken,
                hostUserId,
                Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.HostGroup(snapshot.RoomCode),
                Context.ConnectionAborted);

            await Clients.Caller.FullStateSync(snapshot);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<CreateRoomResultDto> RecoverHostToken(string roomCode)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            (CreateRoomResultDto credentials, RoomSyncSnapshotDto snapshot) =
                await roomDirectory.RecoverHostTokenAsync(
                    roomCode,
                    hostUserId,
                    Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.HostGroup(snapshot.RoomCode),
                Context.ConnectionAborted);

            await Clients.Caller.FullStateSync(snapshot);
            return credentials;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task JoinRoomAsPlayer(string roomCode, string playerSessionId, string displayName)
    {
        Guid? userId = TryGetUserId();
        try
        {
            PlayerJoinResult result = await roomDirectory.JoinRoomAsPlayerAsync(
                roomCode,
                playerSessionId,
                userId,
                displayName,
                Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.PlayersGroup(result.Snapshot.RoomCode),
                Context.ConnectionAborted);

            await Clients.Caller.FullStateSync(result.Snapshot);
            await Clients.Group(GameGroupNames.HostGroup(result.Snapshot.RoomCode))
                .RoomRosterUpdated(result.ActivePlayerCount, result.TopPlayers);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public Task StartNextRound(string roomCode, string hostToken)
    {
        _ = RequireUserId();
        _ = roomCode;
        _ = hostToken;
        throw new HubException("Round execution engine is scheduled for Card 003.");
    }

    [Authorize]
    public Task ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId)
    {
        _ = RequireUserId();
        _ = roomCode;
        _ = hostToken;
        _ = roundId;
        throw new HubException("Round execution engine is scheduled for Card 003.");
    }

    [Authorize]
    public Task ResumePlayback(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        _ = RequireUserId();
        _ = roomCode;
        _ = hostToken;
        _ = roundId;
        _ = audioCurrentTimeMs;
        throw new HubException("Round execution engine is scheduled for Card 003.");
    }

    [Authorize]
    public Task SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        _ = RequireUserId();
        _ = roomCode;
        _ = hostToken;
        _ = roundId;
        _ = audioCurrentTimeMs;
        throw new HubException("Round execution engine is scheduled for Card 003.");
    }

    [Authorize]
    public Task FinishGame(string roomCode, string hostToken)
    {
        _ = RequireUserId();
        _ = roomCode;
        _ = hostToken;
        throw new HubException("Round execution engine is scheduled for Card 003.");
    }

    public Task SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText)
    {
        _ = roomCode;
        _ = playerSessionId;
        _ = roundId;
        _ = guessText;
        throw new HubException("Round execution engine is scheduled for Card 003.");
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
