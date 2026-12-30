using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

[EngineLayer(EngineTier.Kernel)]
public sealed record RoundThemeConfigUpdatedEvent(
    int GameRoundNumber,
    bool IsThemeRound,
    string? SecretThemeAnswer,
    ThemeRevealTiming? RevealTimingOverride,
    ThemeRewardType? RewardTypeOverride);

[EngineLayer(EngineTier.Kernel)]
public sealed record RoundSongDurationUpdatedEvent(
    int GameRoundNumber,
    int? SongDurationSecondsOverride);

[EngineLayer(EngineTier.Kernel)]
public sealed record ThemeGuessSubmittedEvent(
    Guid GuessId,
    int GameRoundNumber,
    int SongNumber,
    string PlayerSessionId,
    Guid PlayerId,
    string DisplayName,
    Guid? TeamId,
    string? TeamName,
    string GuessText);

[EngineLayer(EngineTier.Kernel)]
public sealed record ThemeWinnerSelectedEvent(
    Guid GuessId,
    int GameRoundNumber,
    ThemeRewardType RewardType,
    int BonusPointsAwarded,
    int RaffleTicketsAwarded,
    IReadOnlyList<int> MintedTicketNumbers,
    bool CloseGuesses);

[EngineLayer(EngineTier.Kernel)]
public sealed record ThemeWinnerUnselectedEvent(
    Guid GuessId,
    int GameRoundNumber,
    bool ReopenGuesses);
