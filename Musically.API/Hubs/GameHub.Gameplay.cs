using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;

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
    public Task StartNextSong(string roomCode, string hostToken) =>
        gameFlow.StartNextSongAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            Context.ConnectionAborted);

    [Authorize]
    public Task CompleteScoreboardReveal(string roomCode, string hostToken) =>
        gameFlow.CompleteScoreboardRevealAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            Context.ConnectionAborted);

    public Task NotifyStageRevealCompleted(string roomCode, string displayToken) =>
        gameFlow.NotifyStageRevealCompletedAsync(
            roomCode,
            displayToken,
            Context.ConnectionAborted);

    public Task<RoomScoreboardsDto> GetRoomScoreboards(string roomCode) =>
        gameFlow.GetRoomScoreboardsAsync(roomCode, Context.ConnectionAborted);

    [Authorize]
    public Task ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId) =>
        playback.ConfirmPlaybackStartedAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            roundId,
            Context.ConnectionAborted);

    [Authorize]
    public Task PausePlayback(string roomCode, string hostToken, Guid roundId) =>
        playback.PausePlaybackAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            roundId,
            Context.ConnectionAborted);

    [Authorize]
    public Task SkipCurrentSong(string roomCode, string hostToken, Guid roundId) =>
        playback.SkipCurrentSongAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            roundId,
            Context.ConnectionAborted);

    [Authorize]
    public Task ResumePlayback(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        playback.ResumePlaybackAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            roundId,
            audioCurrentTimeMs,
            Context.ConnectionAborted);

    [Authorize]
    public Task SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs) =>
        playback.SyncPlaybackTimeAsync(
            roomCode,
            RequireUserId(),
            hostToken,
            roundId,
            audioCurrentTimeMs,
            Context.ConnectionAborted);

    public Task SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText) =>
        guessEvaluation.SubmitGuessAsync(
            roomCode,
            playerSessionId,
            roundId,
            guessText,
            caller: Clients.Caller,
            connectionId: Context.ConnectionId,
            cancellationToken: Context.ConnectionAborted);
}
