using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] One FIFO theme guess submitted during a Theme Round.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Single theme guess entry")]
public sealed class ThemeGuessEntry
{
    public required Guid GuessId { get; init; }
    public required int GameRoundNumber { get; init; }
    public required int SongNumber { get; init; }
    public required string PlayerSessionId { get; init; }
    public required Guid PlayerId { get; init; }
    public required string DisplayName { get; init; }
    public Guid? TeamId { get; init; }
    public string? TeamName { get; init; }
    public required string GuessText { get; init; }
    public required DateTimeOffset SubmittedAtUtc { get; init; }
    public bool IsWinner { get; set; }
    public int BonusPointsAwarded { get; set; }
    public int RaffleTicketsAwarded { get; set; }
    public List<int> MintedTicketNumbers { get; } = [];

    public ThemeGuessDto ToDto() => new(
        GuessId,
        GameRoundNumber,
        SongNumber,
        PlayerId,
        DisplayName,
        TeamId,
        TeamName,
        GuessText,
        SubmittedAtUtc,
        IsWinner,
        BonusPointsAwarded,
        RaffleTicketsAwarded);
}

/// <summary>
/// [Layer 0] Authoritative in-memory Theme Round state container (FIFO guesses and closed flags per round).
/// </summary>
[EngineLayer(EngineTier.Kernel, "Per-room Theme Round state")]
public sealed class RoomThemeState
{
    /// <summary>
    /// All submitted theme guesses in strict FIFO arrival order.
    /// </summary>
    public List<ThemeGuessEntry> Guesses { get; } = [];

    /// <summary>
    /// Rounds where guessing has been closed (e.g. first winner selected with <c>CloseThemeGuessesOnSolve</c>).
    /// </summary>
    public Dictionary<int, bool> GuessesClosedByRound { get; } = [];

    public IReadOnlyList<ThemeGuessDto> GetGuessesForRound(int gameRoundNumber) =>
        Guesses
            .Where(g => g.GameRoundNumber == gameRoundNumber)
            .OrderBy(g => g.SubmittedAtUtc)
            .Select(g => g.ToDto())
            .ToArray();

    public bool HasPlayerGuessedSong(int gameRoundNumber, int songNumber, string playerSessionId) =>
        Guesses.Any(g =>
            g.GameRoundNumber == gameRoundNumber &&
            g.SongNumber == songNumber &&
            string.Equals(g.PlayerSessionId, playerSessionId, StringComparison.Ordinal));

    public ThemeGuessEntry? FindGuess(Guid guessId) =>
        Guesses.FirstOrDefault(g => g.GuessId == guessId);

    public IReadOnlyList<ThemeGuessEntry> GetWinnersForRound(int gameRoundNumber) =>
        Guesses.Where(g => g.GameRoundNumber == gameRoundNumber && g.IsWinner).ToArray();

    public bool HasAnyWinnerInRound(int gameRoundNumber) =>
        Guesses.Any(g => g.GameRoundNumber == gameRoundNumber && g.IsWinner);

    public bool IsGuessesClosed(int gameRoundNumber) =>
        GuessesClosedByRound.GetValueOrDefault(gameRoundNumber, false);

    public static ThemeRulesDto GetEffectiveRules(RoomRuntimeState state) =>
        state.Options.Theme ?? ThemeRulesDto.Default;

    public static ThemeRevealTiming GetEffectiveRevealTiming(RoomRuntimeState state, RoomRoundPlanState? plan) =>
        plan?.ThemeRevealTimingOverride ?? GetEffectiveRules(state).RevealTiming;

    public static ThemeRewardType GetEffectiveRewardType(RoomRuntimeState state, RoomRoundPlanState? plan)
    {
        ThemeRewardType requested = plan?.ThemeRewardTypeOverride ?? GetEffectiveRules(state).DefaultRewardType;
        if (requested == ThemeRewardType.RaffleTickets && state.Options.Raffles?.Enabled != true)
        {
            return ThemeRewardType.BonusPoints;
        }

        return requested;
    }

    public static string? ResolveSecretAnswer(RoomRoundPlanState? plan)
    {
        if (plan is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(plan.SecretThemeAnswer))
        {
            return plan.SecretThemeAnswer.Trim();
        }

        return string.IsNullOrWhiteSpace(plan.PlaylistName) ? null : plan.PlaylistName.Trim();
    }

    public static bool CanUndoWinnersNow(RoomRuntimeState state, int gameRoundNumber, RoomRoundPlanState? plan)
    {
        if (plan is null || !plan.IsThemeRound)
        {
            return false;
        }

        if (GetEffectiveRevealTiming(state, plan) != ThemeRevealTiming.EndOfRound)
        {
            return false;
        }

        if (state.Status == RoomStatus.Finished)
        {
            return false;
        }

        // Allowed during the active round and through its RoundSummary (before moving on).
        return state.CurrentGameRoundNumber == gameRoundNumber &&
               state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary;
    }

    public RoundThemeStateDto? BuildRoundThemeStateDto(
        RoomRuntimeState state,
        int gameRoundNumber,
        string? callerPlayerSessionId = null)
    {
        if (gameRoundNumber <= 0)
        {
            return null;
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null || !plan.IsThemeRound)
        {
            return null;
        }

        ThemeRevealTiming timing = GetEffectiveRevealTiming(state, plan);
        ThemeRewardType rewardType = GetEffectiveRewardType(state, plan);
        ThemeRulesDto rules = GetEffectiveRules(state);
        IReadOnlyList<ThemeGuessEntry> winners = GetWinnersForRound(gameRoundNumber);
        bool hasAnyWinner = winners.Count > 0;

        bool isRoundSummaryOrLater =
            state.Status == RoomStatus.Finished ||
            (state.Status == RoomStatus.RoundSummary && state.CurrentGameRoundNumber == gameRoundNumber) ||
            state.CurrentGameRoundNumber > gameRoundNumber;

        string? revealedAnswer = timing switch
        {
            ThemeRevealTiming.OnSolve when hasAnyWinner => ResolveSecretAnswer(plan),
            ThemeRevealTiming.EndOfRound when isRoundSummaryOrLater => ResolveSecretAnswer(plan),
            _ => null
        };

        bool roundAllowsGuessing =
            state.CurrentGameRoundNumber == gameRoundNumber &&
            state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary;

        bool guessesOpen = roundAllowsGuessing && !IsGuessesClosed(gameRoundNumber);

        Guid[] winnerPlayerIds = winners.Select(w => w.PlayerId).Distinct().ToArray();
        Guid[] winnerTeamIds = winners.Where(w => w.TeamId.HasValue).Select(w => w.TeamId!.Value).Distinct().ToArray();

        bool hasCallerGuessedCurrentSong =
            !string.IsNullOrEmpty(callerPlayerSessionId) &&
            state.CurrentGameRoundNumber == gameRoundNumber &&
            HasPlayerGuessedSong(gameRoundNumber, Math.Max(1, state.CurrentSongNumber), callerPlayerSessionId);

        return new RoundThemeStateDto(
            gameRoundNumber,
            IsThemeRound: true,
            GuessesOpen: guessesOpen,
            HasAnyWinner: hasAnyWinner,
            RevealedThemeAnswer: revealedAnswer,
            EffectiveRevealTiming: timing,
            EffectiveRewardType: rewardType,
            EffectiveBonusPoints: rules.DefaultBonusPoints,
            EffectiveRaffleTickets: rules.DefaultRaffleTickets,
            WinnerPlayerIds: winnerPlayerIds,
            WinnerTeamIds: winnerTeamIds,
            CanUndoWinners: CanUndoWinnersNow(state, gameRoundNumber, plan),
            HasCallerGuessedCurrentSong: hasCallerGuessedCurrentSong);
    }
}
