using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Descriptor pairing a <see cref="DecayCurve"/> multiplier function with its plain-English description.
/// Edit equations in <see cref="ScoreCalculator.DecayCurves"/> to tune scoring curves in one place.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record DecayCurveDefinition(
    string Description,
    Func<double, double> RemainingFraction);

/// <summary>
/// [Layer 0] Pure configurable decay score calculator, relative round normalization, and scoreboard reveal pacing helpers.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure scoring and relative normalization rules")]
public static class ScoreCalculator
{
    public const int MaxPoints = 1000;
    public const int MinPoints = 150;
    public const int MaxPointsPerPart = 500;
    public const int MinPointsPerPart = 75;
    public const int DefaultRevealStepIntervalMs = 1500;
    public static readonly int[] AllowedRevealStepIntervalsMs = [0, 1000, 1500, 2000];

    /// <summary>
    /// Single easy-to-edit strategy table for all <see cref="DecayCurve"/> equations.
    /// Each function receives normalized elapsed progress <c>t</c> in <c>[0, 1]</c> and returns
    /// the remaining fraction of <c>(maxPoints - minPoints)</c> above <c>minPoints</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<DecayCurve, DecayCurveDefinition> DecayCurves =
        new Dictionary<DecayCurve, DecayCurveDefinition>
        {
            [DecayCurve.Linear] = new(
                "Points drop at a steady, even pace from start to finish.",
                t => 1.0 - t),
            [DecayCurve.Flat] = new(
                "Same points no matter when you answer during the song.",
                _ => 1.0),
            [DecayCurve.Stepped] = new(
                "Points drop in 4 clear steps every quarter of the song.",
                t => t switch
                {
                    < 0.25 => 1.0,
                    < 0.50 => 0.67,
                    < 0.75 => 0.33,
                    _ => 0.0
                }),
            [DecayCurve.Exponential] = new(
                "Points drop faster early, rewarding quick guesses.",
                t => Math.Pow(1.0 - t, 2))
        };

    public static string GetDecayCurveDescription(DecayCurve curve) =>
        DecayCurves.TryGetValue(curve, out DecayCurveDefinition? def)
            ? def.Description
            : DecayCurves[DecayCurve.Linear].Description;

    /// <summary>
    /// Validates Stage leaderboard reveal cadence presets (`0` Instant, `1000` Fast, `1500` Normal, `2000` Dramatic).
    /// </summary>
    public static int ValidateRevealStepIntervalMs(int intervalMs) =>
        AllowedRevealStepIntervalsMs.Contains(intervalMs)
            ? intervalMs
            : throw new ArgumentException(
                "Stage reveal speed must be one of 0 (Instant), 1000 (1s), 1500 (1.5s), or 2000 (2s) ms.",
                nameof(intervalMs));

    /// <summary>
    /// Computes points awarded for a single-target solve under Classic defaults.
    /// </summary>
    public static int CalculatePoints(int effectiveElapsedMs, int durationMs) =>
        CalculateDecay(effectiveElapsedMs, durationMs, MaxPoints, MinPoints, DecayCurve.Linear);

    /// <summary>
    /// Computes points awarded for a single-target solve using configured <paramref name="rules"/>.
    /// </summary>
    public static int CalculatePoints(int effectiveElapsedMs, int durationMs, ScoringRulesDto rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        int maxPoints = Math.Max(0, rules.MaxSongPoints);
        int minPoints = Math.Clamp(rules.MinFloorPoints, 0, maxPoints);
        return CalculateDecay(effectiveElapsedMs, durationMs, maxPoints, minPoints, rules.DecayCurve);
    }

    /// <summary>
    /// Computes points awarded for one part (Title or Artist) of a dual-guess round under Classic defaults.
    /// </summary>
    public static int CalculatePartPoints(int effectiveElapsedMs, int durationMs) =>
        CalculateDecay(effectiveElapsedMs, durationMs, MaxPointsPerPart, MinPointsPerPart, DecayCurve.Linear);

    /// <summary>
    /// Computes points awarded for solving <paramref name="target"/> using configured <paramref name="rules"/>
    /// and <paramref name="requiredTargets"/>. Non-dual modes (<c>TitleOnly</c>, <c>ArtistOnly</c>, <c>TitleOrArtist</c>)
    /// award 100% of the song's decayed points on the solved target.
    /// </summary>
    public static int CalculatePartPoints(
        int effectiveElapsedMs,
        int durationMs,
        RevealTarget target,
        ScoringRulesDto rules,
        RequiredTargets requiredTargets)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (requiredTargets != RequiredTargets.TitleAndArtist)
        {
            return CalculatePoints(effectiveElapsedMs, durationMs, rules);
        }

        int sharePercent = Math.Clamp(rules.TitlePointSharePercent, 0, 100);
        double share = target == RevealTarget.Title
            ? sharePercent / 100.0
            : (100 - sharePercent) / 100.0;

        int partMax = (int)Math.Round(Math.Max(0, rules.MaxSongPoints) * share, MidpointRounding.AwayFromZero);
        int partMin = (int)Math.Round(Math.Clamp(rules.MinFloorPoints, 0, Math.Max(0, rules.MaxSongPoints)) * share, MidpointRounding.AwayFromZero);
        return CalculateDecay(effectiveElapsedMs, durationMs, partMax, Math.Min(partMin, partMax), rules.DecayCurve);
    }

    /// <summary>
    /// Scales a player's round score into Overall Game points under <c>Relative</c> mode
    /// (round winner(s) earn <paramref name="targetRoundPoints"/> Game pts; others scale proportionally; 0 if top score &lt;= 0).
    /// </summary>
    public static int CalculateRelativeGameScore(
        int playerRoundScore,
        int maxRoundScore,
        int targetRoundPoints = MaxPoints)
    {
        if (maxRoundScore <= 0 || playerRoundScore <= 0 || targetRoundPoints <= 0)
        {
            return 0;
        }

        double normalized = playerRoundScore / (double)maxRoundScore * targetRoundPoints;
        return (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Computes the total number of bottom-up chunked scoreboard reveal steps for <paramref name="playerCount"/> players
    /// (ranks #4..#10, then #11..#20, #21..#30, ... reversed, followed by top-3 solo steps #3, #2, #1).
    /// Example: N=50 -> 8 steps ([#41-#50], [#31-#40], [#21-#30], [#11-#20], [#4-#10], #3, #2, #1);
    /// N=51 -> 9 steps ([#51], [#41-#50], ..., [#4-#10], #3, #2, #1).
    /// </summary>
    public static int ComputeScoreboardRevealStepCount(int playerCount)
    {
        if (playerCount <= 0)
        {
            return 0;
        }

        int soloSteps = Math.Min(playerCount, 3);
        if (playerCount <= 3)
        {
            return soloSteps;
        }

        int firstChunk = 1; // #4..#10
        int aboveTenChunks = playerCount > 10 ? (int)Math.Ceiling((playerCount - 10) / 10.0) : 0;
        return firstChunk + aboveTenChunks + soloSteps;
    }

    /// <summary>
    /// Computes how long the bottom-up chunked scoreboard takes to finish revealing
    /// (step 1 renders immediately at t = 0; remaining chunks of 5 for #6..#N + top 5 one-by-one step at <paramref name="stepIntervalMs"/>).
    /// </summary>
    public static int ComputeScoreboardRevealHoldMs(int playerCount, int stepIntervalMs = DefaultRevealStepIntervalMs)
    {
        if (playerCount <= 1 || stepIntervalMs <= 0)
        {
            return 0;
        }

        int totalSteps = ComputeScoreboardRevealStepCount(playerCount);
        return Math.Max(0, totalSteps - 1) * stepIntervalMs;
    }

    private static int CalculateDecay(
        int effectiveElapsedMs,
        int durationMs,
        int maxPoints,
        int minPoints,
        DecayCurve curve)
    {
        if (durationMs <= 0)
        {
            return minPoints;
        }

        double progress = Math.Clamp(effectiveElapsedMs, 0, durationMs) / (double)durationMs;
        DecayCurveDefinition definition = DecayCurves.TryGetValue(curve, out DecayCurveDefinition? found)
            ? found
            : DecayCurves[DecayCurve.Linear];
        double fraction = Math.Clamp(definition.RemainingFraction(progress), 0.0, 1.0);
        double decayed = minPoints + ((maxPoints - minPoints) * fraction);
        return Math.Clamp((int)Math.Floor(decayed), minPoints, maxPoints);
    }
}
