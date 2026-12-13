using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Queue;
using Musically.API.Game.Stage;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Hubs;

/// <summary>
/// Real-time SignalR hub for Musically trivia rooms.
/// Intentionally has no class-level [Authorize] so anonymous Guest Players can connect freely;
/// all Host methods enforce [Authorize] individually via the Logto OIDC BFF cookie.
/// </summary>
public sealed class GameHub(
    RoomEngineService roomEngine,
    RoomLifecycleService roomLifecycle,
    StageDisplayService stageDisplay,
    RoomOptionsService roomOptions,
    RoomModerationService roomModeration,
    RoundQueueService roundQueue) : Hub<IGameClient>
{
    [Authorize]
    public Task<CreateRoomResultDto> CreateRoom(
        string hostName,
        int totalRounds = 10,
        string providerType = "local",
        string? externalPlaylistId = null) =>
        CreateRoomCoreAsync(
            hostName,
            totalRounds,
            songsPerRound: 1,
            providerType,
            externalPlaylistId,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

    [Authorize]
    public Task<CreateRoomResultDto> CreateGameRoom(
        string hostName,
        int totalRounds = 10,
        int songsPerRound = 5,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs = null,
        ScoringMode scoringMode = ScoringMode.Absolute) =>
        CreateRoomCoreAsync(
            hostName,
            totalRounds,
            songsPerRound,
            providerType,
            externalPlaylistId,
            roundConfigs,
            scoringMode);

    private async Task<CreateRoomResultDto> CreateRoomCoreAsync(
        string hostName,
        int totalRounds,
        int songsPerRound,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            CreateRoomResultDto result = await roomLifecycle.CreateRoomAsync(
                hostUserId,
                hostName,
                totalRounds,
                Context.ConnectionId,
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: providerType,
                externalPlaylistId: externalPlaylistId,
                songsPerRound: songsPerRound,
                roundConfigs: roundConfigs,
                scoringMode: scoringMode,
                cancellationToken: Context.ConnectionAborted);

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
            RoomSyncSnapshotDto snapshot = await roomLifecycle.JoinRoomAsHostAsync(
                roomCode,
                hostToken,
                hostUserId,
                Context.ConnectionId,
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
                await roomLifecycle.RecoverHostTokenAsync(
                    roomCode,
                    hostUserId,
                    Context.ConnectionId,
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
            PlayerJoinResult result = await roomLifecycle.JoinRoomAsPlayerAsync(
                roomCode,
                playerSessionId,
                userId,
                displayName,
                Context.ConnectionId,
                Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.PlayersGroup(result.Snapshot.RoomCode),
                Context.ConnectionAborted);

            await Clients.Caller.FullStateSync(result.Snapshot);
            await Clients.Groups(
                    GameGroupNames.HostGroup(result.Snapshot.RoomCode),
                    GameGroupNames.DisplayGroup(result.Snapshot.RoomCode))
                .RoomRosterUpdated(result.ActivePlayerCount, result.TopPlayers);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task JoinRoomAsDisplay(string roomCode, string displayToken)
    {
        try
        {
            RoomSyncSnapshotDto snapshot = await stageDisplay.JoinRoomAsDisplayAsync(
                roomCode,
                displayToken,
                Context.ConnectionId,
                Context.ConnectionAborted);

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GameGroupNames.DisplayGroup(snapshot.RoomCode),
                Context.ConnectionAborted);

            await Clients.Caller.FullStateSync(snapshot);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task<RoomPlayersPageDto> GetDisplayPlayersPage(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10)
    {
        try
        {
            return await stageDisplay.GetDisplayPlayersPageAsync(
                roomCode,
                displayToken,
                page,
                pageSize,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<DisplayTokenResultDto> GetDisplayToken(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await stageDisplay.GetDisplayTokenAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<DisplayTokenResultDto> RegenerateDisplayToken(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await stageDisplay.RegenerateDisplayTokenAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomPlayersPageDto> GetRoomPlayersPage(string roomCode, int page = 1, int pageSize = 10)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roomLifecycle.GetRoomPlayersPageAsync(
                roomCode,
                hostUserId,
                page,
                pageSize,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task StartNextRound(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.StartNextRoundAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task StartNextSong(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.StartNextSongAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task CompleteScoreboardReveal(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.CompleteScoreboardRevealAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task NotifyStageRevealCompleted(string roomCode, string displayToken)
    {
        try
        {
            await roomEngine.NotifyStageRevealCompletedAsync(
                roomCode,
                displayToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task<RoomScoreboardsDto> GetRoomScoreboards(string roomCode)
    {
        try
        {
            return await roomEngine.GetRoomScoreboardsAsync(roomCode, Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.ConfirmPlaybackStartedAsync(
                roomCode,
                hostUserId,
                hostToken,
                roundId,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task PausePlayback(string roomCode, string hostToken, Guid roundId)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.PausePlaybackAsync(
                roomCode,
                hostUserId,
                hostToken,
                roundId,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task SkipCurrentSong(string roomCode, string hostToken, Guid roundId)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.SkipCurrentSongAsync(
                roomCode,
                hostUserId,
                hostToken,
                roundId,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> GetUpcomingQueue(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.GetUpcomingQueueAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracks(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        string? query = null,
        int limit = 25)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.SearchRoundPlaylistTracksAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                query,
                limit,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> ReorderRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.ReorderRoundQueueAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                orderedUpcomingTrackIds,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> ReplaceQueuedTrack(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.ReplaceQueuedTrackAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                songNumber,
                replacementTrackId,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> AddTrackToRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        Guid trackId)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.AddTrackToRoundQueueAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                trackId,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> RemoveQueuedTrack(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int songNumber)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.RemoveQueuedTrackAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                songNumber,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> SetRoundSongCount(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.SetRoundSongCountAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                targetSongCount,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> ShuffleRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.ShuffleRoundQueueAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomQueueDto> UpdateRoundPlaylist(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        string providerType,
        string? externalPlaylistId,
        string? playlistName)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roundQueue.UpdateRoundPlaylistAsync(
                roomCode,
                hostUserId,
                hostToken,
                gameRoundNumber,
                providerType,
                externalPlaylistId,
                playlistName,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<ModerationRosterPageDto> GetModerationRoster(
        string roomCode,
        string hostToken,
        string? search = null,
        int page = 1,
        int pageSize = 20)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roomModeration.GetModerationRosterAsync(
                roomCode,
                hostUserId,
                hostToken,
                search,
                page,
                pageSize,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<ModerationPlayerDto> AdjustPlayerScore(
        string roomCode,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason = null)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roomModeration.AdjustPlayerScoreAsync(
                roomCode,
                hostUserId,
                hostToken,
                playerId,
                gameRoundNumber,
                deltaPoints,
                reason,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task KickPlayer(
        string roomCode,
        string hostToken,
        Guid playerId,
        string? reason = null)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomModeration.KickPlayerAsync(
                roomCode,
                hostUserId,
                hostToken,
                playerId,
                reason,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task ResumePlayback(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.ResumePlaybackAsync(
                roomCode,
                hostUserId,
                hostToken,
                roundId,
                audioCurrentTimeMs,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomEngine.SyncPlaybackTimeAsync(
                roomCode,
                hostUserId,
                hostToken,
                roundId,
                audioCurrentTimeMs,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task FinishGame(string roomCode, string hostToken)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomLifecycle.FinishGameAsync(
                roomCode,
                hostUserId,
                hostToken,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task SetAutoAdvance(
        string roomCode,
        string hostToken,
        bool enabled,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            await roomOptions.SetAutoAdvanceAsync(
                roomCode,
                hostUserId,
                hostToken,
                enabled,
                summaryDurationMs,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    [Authorize]
    public async Task<RoomOptionsDto> UpdateRoomOptions(
        string roomCode,
        string hostToken,
        UpdateRoomOptionsInputDto options)
    {
        Guid hostUserId = RequireUserId();
        try
        {
            return await roomOptions.UpdateRoomOptionsAsync(
                roomCode,
                hostUserId,
                hostToken,
                options,
                Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText)
    {
        try
        {
            await roomEngine.SubmitGuessAsync(
                roomCode,
                playerSessionId,
                roundId,
                guessText,
                caller: Clients.Caller,
                connectionId: Context.ConnectionId,
                cancellationToken: Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await roomLifecycle.HandleDisconnectAsync(Context.ConnectionId, CancellationToken.None);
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
