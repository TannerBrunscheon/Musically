using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Theme;

/// <summary>
/// [Layer 2] Pure decision helpers for Theme Round configuration, FIFO player guesses (1/player/song),
/// Host multi-winner selection, Team deduplication, Raffle Ticket rewards (#55), and EndOfRound-only Undo.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Theme Round authoring, guessing, and multi-winner decisions")]
public static class ThemeDecisions
{
    public static RoundThemeConfigDto DecideUpdateRoundThemeConfig(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        RoundThemeConfigDto rawConfig,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        ArgumentNullException.ThrowIfNull(rawConfig);

        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null)
        {
            throw new InvalidOperationException($"Game round {gameRoundNumber} not found.");
        }

        if (state.Status == RoomStatus.Finished)
        {
            throw new InvalidOperationException("Cannot edit Theme settings after the game has finished.");
        }

        if (plan.PlayedSongsCount > 0 ||
            plan.IsCompleted ||
            (state.CurrentGameRoundNumber == gameRoundNumber && !state.IsLobby) ||
            state.CurrentGameRoundNumber > gameRoundNumber)
        {
            throw new InvalidOperationException($"Cannot change Theme settings once Round {gameRoundNumber} has started.");
        }

        string? secretAnswer = string.IsNullOrWhiteSpace(rawConfig.SecretThemeAnswer)
            ? null
            : rawConfig.SecretThemeAnswer.Trim();
        if (secretAnswer is not null && secretAnswer.Length > ThemeRulesDto.MaxSecretAnswerLength)
        {
            secretAnswer = secretAnswer[..ThemeRulesDto.MaxSecretAnswerLength].Trim();
        }

        ThemeRevealTiming? timingOverride = rawConfig.RevealTimingOverride.HasValue &&
                                            Enum.IsDefined(rawConfig.RevealTimingOverride.Value)
            ? rawConfig.RevealTimingOverride.Value
            : null;

        ThemeRewardType? rewardOverride = rawConfig.RewardTypeOverride.HasValue &&
                                          Enum.IsDefined(rawConfig.RewardTypeOverride.Value)
            ? rawConfig.RewardTypeOverride.Value
            : null;

        if (rewardOverride == ThemeRewardType.RaffleTickets && state.Options.Raffles?.Enabled != true)
        {
            throw new InvalidOperationException("Raffle Tickets reward requires Drink Raffles to be enabled in Game Rules.");
        }

        state.RecordAndApplyEvent(
            new RoundThemeConfigUpdatedEvent(
                gameRoundNumber,
                rawConfig.IsThemeRound,
                secretAnswer,
                timingOverride,
                rewardOverride),
            nowUtc);

        return new RoundThemeConfigDto(rawConfig.IsThemeRound, secretAnswer, timingOverride, rewardOverride);
    }

    public static int? DecideUpdateRoundSongDuration(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int? songDurationSecondsOverride,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null)
        {
            throw new InvalidOperationException($"Game round {gameRoundNumber} not found.");
        }

        if (state.Status == RoomStatus.Finished)
        {
            throw new InvalidOperationException("Cannot edit Song Duration after the game has finished.");
        }

        if (plan.PlayedSongsCount > 0 ||
            plan.IsCompleted ||
            (state.CurrentGameRoundNumber == gameRoundNumber && !state.IsLobby) ||
            state.CurrentGameRoundNumber > gameRoundNumber)
        {
            throw new InvalidOperationException($"Cannot change Song Duration once Round {gameRoundNumber} has started.");
        }

        int? normalized = songDurationSecondsOverride.HasValue
            ? RoomOptionsNormalizer.ClampSongDurationSeconds(songDurationSecondsOverride.Value)
            : null;

        state.RecordAndApplyEvent(
            new RoundSongDurationUpdatedEvent(gameRoundNumber, normalized),
            nowUtc);

        return normalized;
    }

    public static ThemeGuessDto DecideSubmitThemeGuess(
        RoomRuntimeState state,
        string playerSessionId,
        string rawGuessText,
        DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(playerSessionId) ||
            !state.PlayersBySessionId.TryGetValue(playerSessionId, out RoomPlayerState? player))
        {
            throw new InvalidOperationException("Join the room before submitting a theme guess.");
        }

        int gameRoundNumber = state.CurrentGameRoundNumber;
        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null || !plan.IsThemeRound)
        {
            throw new InvalidOperationException("This round is not a Theme Round.");
        }

        if (state.Status is not (RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary))
        {
            throw new InvalidOperationException("Theme guesses are closed.");
        }

        if (state.Theme.IsGuessesClosed(gameRoundNumber))
        {
            throw new InvalidOperationException("Theme guesses are closed because the theme has been solved.");
        }

        int songNumber = Math.Max(1, state.CurrentSongNumber);
        if (state.Theme.HasPlayerGuessedSong(gameRoundNumber, songNumber, playerSessionId))
        {
            throw new InvalidOperationException("You already submitted a theme guess for this song.");
        }

        string trimmed = (rawGuessText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("Enter a theme guess before submitting.");
        }

        if (trimmed.Length > ThemeRulesDto.MaxGuessLength)
        {
            trimmed = trimmed[..ThemeRulesDto.MaxGuessLength].Trim();
        }

        string? teamName = player.TeamId.HasValue && state.TeamsById.TryGetValue(player.TeamId.Value, out RoomTeamState? team)
            ? team.Name
            : null;

        Guid guessId = Guid.NewGuid();
        state.RecordAndApplyEvent(
            new ThemeGuessSubmittedEvent(
                guessId,
                gameRoundNumber,
                songNumber,
                player.PlayerSessionId,
                player.PublicPlayerId,
                player.DisplayName,
                player.TeamId,
                teamName,
                trimmed),
            nowUtc);

        return state.Theme.FindGuess(guessId)!.ToDto();
    }

    public static ThemeGuessDto DecideSelectThemeWinner(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid guessId,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        ThemeGuessEntry? guess = state.Theme.FindGuess(guessId)
            ?? throw new InvalidOperationException("Theme guess not found.");

        if (guess.IsWinner)
        {
            return guess.ToDto();
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(guess.GameRoundNumber);
        if (plan is null || !plan.IsThemeRound)
        {
            throw new InvalidOperationException("This round is not a Theme Round.");
        }

        ThemeRulesDto rules = RoomThemeState.GetEffectiveRules(state);
        ThemeRewardType rewardType = RoomThemeState.GetEffectiveRewardType(state, plan);

        // In Teams mode, deduplicate rewards per distinct winning TeamId in this round
        // so selecting two teammates credits the team once without double-dipping.
        bool alreadyAwardedSameTeam =
            state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams &&
            guess.TeamId.HasValue &&
            state.Theme.GetWinnersForRound(guess.GameRoundNumber)
                .Any(w => w.TeamId == guess.TeamId);

        int bonusPoints = 0;
        int raffleTicketCount = 0;
        List<int> mintedTicketNumbers = [];

        if (!alreadyAwardedSameTeam)
        {
            if (rewardType == ThemeRewardType.RaffleTickets && state.Options.Raffles?.Enabled == true)
            {
                raffleTicketCount = Math.Clamp(rules.DefaultRaffleTickets, ThemeRulesDto.MinRaffleTickets, ThemeRulesDto.MaxRaffleTickets);
                int nextTicketNumber = state.Raffles.NextTicketNumber;
                for (int i = 0; i < raffleTicketCount; i++)
                {
                    mintedTicketNumbers.Add(nextTicketNumber + i);
                }
            }
            else
            {
                bonusPoints = Math.Clamp(rules.DefaultBonusPoints, ThemeRulesDto.MinBonusPoints, ThemeRulesDto.MaxBonusPoints);
            }
        }

        bool closeGuesses = rules.CloseThemeGuessesOnSolve;
        state.RecordAndApplyEvent(
            new ThemeWinnerSelectedEvent(
                guess.GuessId,
                guess.GameRoundNumber,
                rewardType,
                bonusPoints,
                raffleTicketCount,
                mintedTicketNumbers,
                closeGuesses),
            nowUtc);

        return guess.ToDto();
    }

    public static ThemeGuessDto DecideUnselectThemeWinner(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid guessId,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        ThemeGuessEntry? guess = state.Theme.FindGuess(guessId)
            ?? throw new InvalidOperationException("Theme guess not found.");

        if (!guess.IsWinner)
        {
            return guess.ToDto();
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(guess.GameRoundNumber);
        if (!RoomThemeState.CanUndoWinnersNow(state, guess.GameRoundNumber, plan))
        {
            throw new InvalidOperationException("Theme winners can only be undone when reveal timing is End of Round and before the round ends.");
        }

        state.RecordAndApplyEvent(
            new ThemeWinnerUnselectedEvent(guess.GuessId, guess.GameRoundNumber, ReopenGuesses: true),
            nowUtc);

        return guess.ToDto();
    }
}
