using Musically.API.Contracts;

namespace Musically.API.Game.Grains;

/// <summary>
/// Partial class hosting Theme Round RPCs so <see cref="RoomGrain"/> stays within the 500-line ceiling.
/// </summary>
internal sealed partial class RoomGrain
{
    public async Task<RoundThemeConfigDto> UpdateRoundThemeConfigAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        RoundThemeConfigDto config)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.UpdateRoundThemeConfigAsync(RequireState(), hostUserId, hostToken, gameRoundNumber, config);
    }

    public async Task<int?> UpdateRoundSongDurationAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int? songDurationSecondsOverride)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.UpdateRoundSongDurationAsync(
            RequireState(),
            hostUserId,
            hostToken,
            gameRoundNumber,
            songDurationSecondsOverride);
    }

    public async Task<ThemeGuessDto> SubmitThemeGuessAsync(string normalizedPlayerSessionId, string guessText)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.SubmitThemeGuessAsync(RequireState(), normalizedPlayerSessionId, guessText);
    }

    public Task<IReadOnlyList<ThemeGuessDto>> GetHostThemeGuessesAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return Task.FromResult(handler.GetHostThemeGuesses(RequireState(), hostUserId, hostToken, gameRoundNumber));
    }

    public async Task<ThemeGuessDto> SelectThemeWinnerAsync(Guid hostUserId, string hostToken, Guid guessId)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.SelectThemeWinnerAsync(RequireState(), hostUserId, hostToken, guessId);
    }

    public async Task<ThemeGuessDto> UnselectThemeWinnerAsync(Guid hostUserId, string hostToken, Guid guessId)
    {
        RoomGrainThemeHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.UnselectThemeWinnerAsync(RequireState(), hostUserId, hostToken, guessId);
    }
}
