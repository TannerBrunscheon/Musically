using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    [Authorize]
    public Task<RoomQueueDto> GetUpcomingQueue(string roomCode, string hostToken) =>
        roundQueue.GetUpcomingQueueAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            Context.ConnectionAborted);

    [Authorize]
    public Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracks(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        string? query = null,
        int limit = 25) =>
        roundQueue.SearchRoundPlaylistTracksAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            query,
            limit,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> ReorderRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds) =>
        roundQueue.ReorderRoundQueueAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            orderedUpcomingTrackIds,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> ReplaceQueuedTrack(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId) =>
        roundQueue.ReplaceQueuedTrackAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            songNumber,
            replacementTrackId,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> AddTrackToRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        Guid trackId) =>
        roundQueue.AddTrackToRoundQueueAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            trackId,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> RemoveQueuedTrack(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int songNumber) =>
        roundQueue.RemoveQueuedTrackAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            songNumber,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> SetRoundSongCount(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount) =>
        roundQueue.SetRoundSongCountAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            targetSongCount,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> ShuffleRoundQueue(
        string roomCode,
        string hostToken,
        int gameRoundNumber) =>
        roundQueue.ShuffleRoundQueueAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> UpdateRoundPlaylist(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        string providerType,
        string? externalPlaylistId,
        string? playlistName) =>
        roundQueue.UpdateRoundPlaylistAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            providerType,
            externalPlaylistId,
            playlistName,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> AddGameRound(
        string roomCode,
        string hostToken,
        string providerType,
        string? externalPlaylistId,
        string? playlistName,
        int songCount) =>
        roundQueue.AddGameRoundAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            providerType,
            externalPlaylistId,
            playlistName,
            songCount,
            Context.ConnectionAborted);

    [Authorize]
    public Task<RoomQueueDto> RemoveGameRound(
        string roomCode,
        string hostToken,
        int gameRoundNumber) =>
        roundQueue.RemoveGameRoundAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            Context.ConnectionAborted);

    [Authorize]
    public Task<ModerationRosterPageDto> GetModerationRoster(
        string roomCode,
        string hostToken,
        string? search = null,
        int page = 1,
        int pageSize = 20) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetModerationRosterAsync(RequireUserId(), hostToken, search, page, pageSize);

    [Authorize]
    public Task<ModerationPlayerDto> AdjustPlayerScore(
        string roomCode,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason = null)
    {
        if (deltaPoints == 0)
        {
            throw new ArgumentException("Score adjustment delta must be non-zero.", nameof(deltaPoints));
        }

        if (deltaPoints is < -100_000 or > 100_000)
        {
            throw new ArgumentException("Score adjustment delta must be between -100,000 and +100,000.", nameof(deltaPoints));
        }

        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .AdjustPlayerScoreAsync(RequireUserId(), hostToken, playerId, gameRoundNumber, deltaPoints, reason);
    }

    [Authorize]
    public Task KickPlayer(
        string roomCode,
        string hostToken,
        Guid playerId,
        string? reason = null) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .KickPlayerAsync(RequireUserId(), hostToken, playerId, reason);
}
