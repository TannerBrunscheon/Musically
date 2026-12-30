using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Raffles;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure normalization and clamping rules for <see cref="RoomOptionsDto"/> and its nested rule records.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure RoomOptionsDto normalization & clamping rules")]
public static class RoomOptionsNormalizer
{
    public const int DefaultSummaryDurationMs = 10000;
    public const int MinSummaryDurationMs = 3000;
    public const int MaxSummaryDurationMs = 30000;

    public const int DefaultSongDurationSeconds = 60;
    public const int MinSongDurationSeconds = 15;
    public const int MaxSongDurationSeconds = 90;

    public static int ClampSummaryDurationMs(int summaryDurationMs) =>
        Math.Clamp(summaryDurationMs, MinSummaryDurationMs, MaxSummaryDurationMs);

    public static int ClampSongDurationSeconds(int songDurationSeconds) =>
        Math.Clamp(songDurationSeconds, MinSongDurationSeconds, MaxSongDurationSeconds);

    /// <summary>
    /// Computes the effective song guess window in milliseconds, capping to the track's own
    /// duration when positive so audio playback never runs past EOF.
    /// </summary>
    public static int ResolveEffectiveSongDurationMs(int trackDurationMs, int configuredSongDurationSeconds)
    {
        int configuredMs = ClampSongDurationSeconds(configuredSongDurationSeconds) * 1000;
        return trackDurationMs > 0
            ? Math.Min(configuredMs, trackDurationMs)
            : configuredMs;
    }

    public static RoomOptionsDto NormalizeOptions(RoomOptionsDto options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            Scoring = NormalizeScoringRules(options.Scoring ?? new ScoringRulesDto()),
            Reveals = NormalizeRevealRules(options.Reveals ?? new RevealRulesDto()),
            Matching = NormalizeMatchingRules(options.Matching ?? new MatchingRulesDto()),
            Pacing = NormalizePacingRules(options.Pacing ?? new PacingRulesDto()),
            SummaryDurationMs = ClampSummaryDurationMs(options.SummaryDurationMs),
            ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs),
            Raffles = options.Raffles ?? RaffleOptionsDto.CreateDefault(enabled: true),
            Theme = NormalizeThemeRules(options.Theme ?? ThemeRulesDto.Default),
            Chat = options.Chat ?? ChatOptionsDto.Default
        };
    }

    public static ThemeRulesDto NormalizeThemeRules(ThemeRulesDto theme) =>
        theme with
        {
            DefaultRewardType = Enum.IsDefined(theme.DefaultRewardType)
                ? theme.DefaultRewardType
                : ThemeRewardType.BonusPoints,
            DefaultBonusPoints = Math.Clamp(theme.DefaultBonusPoints, ThemeRulesDto.MinBonusPoints, ThemeRulesDto.MaxBonusPoints),
            DefaultRaffleTickets = Math.Clamp(theme.DefaultRaffleTickets, ThemeRulesDto.MinRaffleTickets, ThemeRulesDto.MaxRaffleTickets),
            RevealTiming = Enum.IsDefined(theme.RevealTiming)
                ? theme.RevealTiming
                : ThemeRevealTiming.EndOfRound
        };

    public static ScoringRulesDto NormalizeScoringRules(ScoringRulesDto scoring)
    {
        int maxPoints = Math.Clamp(scoring.MaxSongPoints, 100, 10000);
        int minFloor = Math.Clamp(scoring.MinFloorPoints, 0, maxPoints);
        int titleShare = Math.Clamp(scoring.TitlePointSharePercent, 0, 100);
        int penalty = Math.Clamp(scoring.WrongGuessPenalty, 0, maxPoints);
        int relativeTarget = Math.Clamp(scoring.RelativeRoundTargetPoints, 100, 10000);
        return scoring with
        {
            MaxSongPoints = maxPoints,
            MinFloorPoints = minFloor,
            TitlePointSharePercent = titleShare,
            WrongGuessPenalty = penalty,
            RelativeRoundTargetPoints = relativeTarget
        };
    }

    public static RevealRulesDto NormalizeRevealRules(RevealRulesDto reveals) =>
        reveals with
        {
            MaxRevealPercent = Math.Clamp(reveals.MaxRevealPercent, 0, 100),
            InitialSilenceSeconds = Math.Clamp(reveals.InitialSilenceSeconds, 0, 60),
            FinalRevealBufferSeconds = Math.Clamp(reveals.FinalRevealBufferSeconds, 0, 30)
        };

    public static MatchingRulesDto NormalizeMatchingRules(MatchingRulesDto matching) =>
        matching with
        {
            WrongGuessCooldownMs = Math.Clamp(matching.WrongGuessCooldownMs, 0, 10000),
            MaxGuessesPerSong = matching.MaxGuessesPerSong.HasValue
                ? Math.Clamp(matching.MaxGuessesPerSong.Value, 1, 50)
                : null
        };

    public static PacingRulesDto NormalizePacingRules(PacingRulesDto pacing)
    {
        int threshold = pacing.EndSongEarlyMode switch
        {
            EndSongEarlyMode.PercentSolved => Math.Clamp(pacing.EndSongEarlyThreshold, 1, 100),
            EndSongEarlyMode.FirstNSolvers => Math.Clamp(pacing.EndSongEarlyThreshold, 1, 100),
            _ => Math.Clamp(pacing.EndSongEarlyThreshold, 0, 100)
        };
        return pacing with
        {
            EndSongEarlyThreshold = threshold,
            SongDurationSeconds = ClampSongDurationSeconds(pacing.SongDurationSeconds)
        };
    }
}
