using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    [Authorize]
    public Task<RoundThemeConfigDto> UpdateRoundThemeConfig(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        RoundThemeConfigDto config)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).UpdateRoundThemeConfigAsync(RequireUserId(), hostToken, gameRoundNumber, config);
    }

    [Authorize]
    public Task<int?> UpdateRoundSongDuration(
        string roomCode,
        string hostToken,
        int gameRoundNumber,
        int? songDurationSecondsOverride)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).UpdateRoundSongDurationAsync(
            RequireUserId(),
            hostToken,
            gameRoundNumber,
            songDurationSecondsOverride);
    }

    public Task<ThemeGuessDto> SubmitThemeGuess(string roomCode, string playerSessionId, string guessText)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).SubmitThemeGuessAsync(sid, guessText);
    }

    [Authorize]
    public Task<IReadOnlyList<ThemeGuessDto>> GetHostThemeGuesses(
        string roomCode,
        string hostToken,
        int gameRoundNumber)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).GetHostThemeGuessesAsync(RequireUserId(), hostToken, gameRoundNumber);
    }

    [Authorize]
    public Task<ThemeGuessDto> SelectThemeWinner(string roomCode, string hostToken, Guid guessId)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).SelectThemeWinnerAsync(RequireUserId(), hostToken, guessId);
    }

    [Authorize]
    public Task<ThemeGuessDto> UnselectThemeWinner(string roomCode, string hostToken, Guid guessId)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).UnselectThemeWinnerAsync(RequireUserId(), hostToken, guessId);
    }
}
