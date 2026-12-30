using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Theme;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal handler executing Theme Round authoring, FIFO player guesses,
/// Host multi-winner selection, and EndOfRound-only Undo inside <see cref="RoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain Theme Round turn handler")]
internal sealed class RoomGrainThemeHandler(
    RoomBroadcaster broadcaster,
    GameTimeProvider timeProvider)
{
    public async Task<RoundThemeConfigDto> UpdateRoundThemeConfigAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        RoundThemeConfigDto config)
    {
        RoundThemeConfigDto updated = ThemeDecisions.DecideUpdateRoundThemeConfig(
            state,
            hostUserId,
            hostToken,
            gameRoundNumber,
            config,
            timeProvider.GetUtcNow());

        await BroadcastThemeStateAsync(state, gameRoundNumber);
        await broadcaster.Host(state.RoomCode).RoomQueueUpdated(state.BuildRoomQueue());
        return updated;
    }

    public async Task<int?> UpdateRoundSongDurationAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int? songDurationSecondsOverride)
    {
        int? updated = ThemeDecisions.DecideUpdateRoundSongDuration(
            state,
            hostUserId,
            hostToken,
            gameRoundNumber,
            songDurationSecondsOverride,
            timeProvider.GetUtcNow());

        await broadcaster.Host(state.RoomCode).RoomQueueUpdated(state.BuildRoomQueue());
        return updated;
    }

    public async Task<ThemeGuessDto> SubmitThemeGuessAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        string guessText)
    {
        ThemeGuessDto submitted = ThemeDecisions.DecideSubmitThemeGuess(
            state,
            normalizedPlayerSessionId,
            guessText,
            timeProvider.GetUtcNow());

        await broadcaster.Host(state.RoomCode)
            .HostThemeGuessesUpdated(submitted.GameRoundNumber, state.Theme.GetGuessesForRound(submitted.GameRoundNumber));
        return submitted;
    }

    public IReadOnlyList<ThemeGuessDto> GetHostThemeGuesses(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber)
    {
        Game.Shared.HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        return state.Theme.GetGuessesForRound(gameRoundNumber);
    }

    public async Task<ThemeGuessDto> SelectThemeWinnerAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid guessId)
    {
        ThemeGuessDto winner = ThemeDecisions.DecideSelectThemeWinner(
            state,
            hostUserId,
            hostToken,
            guessId,
            timeProvider.GetUtcNow());

        await BroadcastThemeStateAsync(state, winner.GameRoundNumber);
        await broadcaster.Host(state.RoomCode)
            .HostThemeGuessesUpdated(winner.GameRoundNumber, state.Theme.GetGuessesForRound(winner.GameRoundNumber));
        await broadcaster.HostAndDisplay(state.RoomCode)
            .RoomRosterUpdated(state.ActiveConnectedPlayerCount(), state.BuildTopLeaderboard());
        if (winner.RaffleTicketsAwarded > 0)
        {
            await broadcaster.Host(state.RoomCode).RaffleHostLedgerUpdated(state.Raffles.BuildHostLedger(state));
        }

        return winner;
    }

    public async Task<ThemeGuessDto> UnselectThemeWinnerAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid guessId)
    {
        ThemeGuessDto unselected = ThemeDecisions.DecideUnselectThemeWinner(
            state,
            hostUserId,
            hostToken,
            guessId,
            timeProvider.GetUtcNow());

        await BroadcastThemeStateAsync(state, unselected.GameRoundNumber);
        await broadcaster.Host(state.RoomCode)
            .HostThemeGuessesUpdated(unselected.GameRoundNumber, state.Theme.GetGuessesForRound(unselected.GameRoundNumber));
        await broadcaster.HostAndDisplay(state.RoomCode)
            .RoomRosterUpdated(state.ActiveConnectedPlayerCount(), state.BuildTopLeaderboard());
        await broadcaster.Host(state.RoomCode).RaffleHostLedgerUpdated(state.Raffles.BuildHostLedger(state));
        return unselected;
    }

    private async Task BroadcastThemeStateAsync(RoomRuntimeState state, int gameRoundNumber)
    {
        if (state.CurrentGameRoundNumber == gameRoundNumber)
        {
            RoundThemeStateDto? dto = state.Theme.BuildRoundThemeStateDto(state, gameRoundNumber);
            await broadcaster.Room(state.RoomCode).RoundThemeUpdated(dto);
        }
    }
}
