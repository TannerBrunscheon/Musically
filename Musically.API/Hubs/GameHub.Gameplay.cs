using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    [Authorize]
    public Task StartNextRound(string roomCode, string hostToken) =>
        gameFlow.StartNextRoundAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            Context.ConnectionAborted);

    [Authorize]
    public Task CompleteScoreboardReveal(string roomCode, string hostToken) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .CompleteScoreboardRevealAsync(RequireUserId(), hostToken);

    [Authorize]
    public Task SetStageJoinQrOverlay(string roomCode, string hostToken, bool showJoinQrOverlay) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SetStageJoinQrOverlayAsync(RequireUserId(), hostToken, showJoinQrOverlay);

    public Task<RoomScoreboardsDto> GetRoomScoreboards(string roomCode) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetRoomScoreboardsAsync();

    [Authorize]
    public Task ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .ConfirmPlaybackStartedAsync(RequireUserId(), hostToken, roundId);

    [Authorize]
    public Task PausePlayback(string roomCode, string hostToken, Guid roundId) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .PausePlaybackAsync(RequireUserId(), hostToken, roundId);

    [Authorize]
    public Task SkipCurrentSong(string roomCode, string hostToken, Guid roundId) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SkipCurrentSongAsync(RequireUserId(), hostToken, roundId);

    [Authorize]
    public Task ResumePlayback(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .ResumePlaybackAsync(RequireUserId(), hostToken, roundId, audioCurrentTimeMs);

    [Authorize]
    public Task SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SyncPlaybackTimeAsync(RequireUserId(), hostToken, roundId, audioCurrentTimeMs);

    public Task SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SubmitGuessAsync(
                RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId),
                roundId,
                guessText,
                Context.ConnectionId);

    public Task<bool> PassCurrentSong(string roomCode, string playerSessionId, Guid roundId) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .PassCurrentSongAsync(
                RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId),
                roundId);
}
