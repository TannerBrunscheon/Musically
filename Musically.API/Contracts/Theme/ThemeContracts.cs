namespace Musically.API.Contracts;

/// <summary>
/// Controls when a Theme Round's answer is revealed on the Stage Display (/stage).
/// </summary>
public enum ThemeRevealTiming
{
    OnSolve = 0,
    EndOfRound = 1,
    Never = 2
}

/// <summary>
/// Reward granted when the Host selects a winning Theme Round guess.
/// </summary>
public enum ThemeRewardType
{
    BonusPoints = 0,
    RaffleTickets = 1
}

/// <summary>
/// Game-wide Theme Round &amp; Playlist Privacy defaults nested on <see cref="RoomOptionsDto"/>.
/// Lobby-locked inside Game Rules (#121) and inheritable by League defaults (#67).
/// </summary>
[GenerateSerializer]
public sealed record ThemeRulesDto(
    [property: Id(0)] bool HidePlaylistNames = true,
    [property: Id(1)] ThemeRewardType DefaultRewardType = ThemeRewardType.BonusPoints,
    [property: Id(2)] int DefaultBonusPoints = 500,
    [property: Id(3)] int DefaultRaffleTickets = 1,
    [property: Id(4)] ThemeRevealTiming RevealTiming = ThemeRevealTiming.EndOfRound,
    [property: Id(5)] bool CloseThemeGuessesOnSolve = true)
{
    public const int MinBonusPoints = 50;
    public const int MaxBonusPoints = 5000;
    public const int MinRaffleTickets = 1;
    public const int MaxRaffleTickets = 10;
    public const int MaxGuessLength = 80;
    public const int MaxSecretAnswerLength = 80;
    public static ThemeRulesDto Default { get; } = new();
}

/// <summary>
/// Host-only per-round Theme Round authoring settings.
/// Null overrides inherit from <see cref="ThemeRulesDto"/>.
/// </summary>
[GenerateSerializer]
public sealed record RoundThemeConfigDto(
    [property: Id(0)] bool IsThemeRound,
    [property: Id(1)] string? SecretThemeAnswer = null,
    [property: Id(2)] ThemeRevealTiming? RevealTimingOverride = null,
    [property: Id(3)] ThemeRewardType? RewardTypeOverride = null);

/// <summary>
/// Host-only FIFO theme guess entry. No automatic text matching is performed.
/// </summary>
[GenerateSerializer]
public sealed record ThemeGuessDto(
    [property: Id(0)] Guid GuessId,
    [property: Id(1)] int GameRoundNumber,
    [property: Id(2)] int SongNumber,
    [property: Id(3)] Guid PlayerId,
    [property: Id(4)] string DisplayName,
    [property: Id(5)] Guid? TeamId,
    [property: Id(6)] string? TeamName,
    [property: Id(7)] string GuessText,
    [property: Id(8)] DateTimeOffset SubmittedAtUtc,
    [property: Id(9)] bool IsWinner,
    [property: Id(10)] int BonusPointsAwarded = 0,
    [property: Id(11)] int RaffleTicketsAwarded = 0);

/// <summary>
/// Public Theme Round status broadcast to Stage Display and Players without leaking unrevealed answers.
/// </summary>
[GenerateSerializer]
public sealed record RoundThemeStateDto(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] bool IsThemeRound,
    [property: Id(2)] bool GuessesOpen,
    [property: Id(3)] bool HasAnyWinner,
    [property: Id(4)] string? RevealedThemeAnswer,
    [property: Id(5)] ThemeRevealTiming EffectiveRevealTiming,
    [property: Id(6)] ThemeRewardType EffectiveRewardType,
    [property: Id(7)] int EffectiveBonusPoints,
    [property: Id(8)] int EffectiveRaffleTickets,
    [property: Id(9)] IReadOnlyList<Guid> WinnerPlayerIds,
    [property: Id(10)] IReadOnlyList<Guid> WinnerTeamIds,
    [property: Id(11)] bool CanUndoWinners = false,
    [property: Id(12)] bool HasCallerGuessedCurrentSong = false);
