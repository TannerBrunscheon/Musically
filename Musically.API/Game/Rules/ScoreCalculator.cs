using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure decay score calculator, relative round normalization, and scoreboard reveal pacing helpers.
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
    /// Validates Stage leaderboard reveal cadence presets (`0` Instant, `1000` Fast, `1500` Normal, `2000` Dramatic).
    /// </summary>
    public static int ValidateRevealStepIntervalMs(int intervalMs) =>
        AllowedRevealStepIntervalsMs.Contains(intervalMs)
            ? intervalMs
            : throw new ArgumentException(
                "Stage reveal speed must be one of 0 (Instant), 1000 (1s), 1500 (1.5s), or 2000 (2s) ms.",
                nameof(intervalMs));

    /// <summary>
    /// Computes points awarded for a single-target solve at <paramref name="effectiveElapsedMs"/>
    /// within a round of <paramref name="durationMs"/>.
    /// </summary>
    public static int CalculatePoints(int effectiveElapsedMs, int durationMs) =>
        CalculateLinearDecay(effectiveElapsedMs, durationMs, MaxPoints, MinPoints);

    /// <summary>
    /// Computes points awarded for one part (Title or Artist) of a dual-guess round,
    /// capped so solving both parts at 0 ms earns <see cref="MaxPoints"/> (500 + 500) total.
    /// </summary>
    public static int CalculatePartPoints(int effectiveElapsedMs, int durationMs) =>
        CalculateLinearDecay(effectiveElapsedMs, durationMs, MaxPointsPerPart, MinPointsPerPart);

    /// <summary>
    /// Scales a player's round score into Overall Game points under <c>Relative</c> mode
    /// (round winner(s) earn 1,000 Game pts; others scale proportionally; 0 if top score &lt;= 0).
    /// </summary>
    public static int CalculateRelativeGameScore(int playerRoundScore, int maxRoundScore)
    {
        if (maxRoundScore <= 0 || playerRoundScore <= 0)
        {
            return 0;
        }

        double normalized = playerRoundScore / (double)maxRoundScore * MaxPoints;
        return (int)Math.Round(normalized, MidpointRounding.AwayFromZero);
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

        int chunksBelowTop5 = playerCount > 5 ? (int)Math.Ceiling((playerCount - 5) / 5.0) : 0;
        int topSteps = Math.Min(playerCount, 5);
        int totalSteps = chunksBelowTop5 + topSteps;
        return Math.Max(0, totalSteps - 1) * stepIntervalMs;
    }

    private static int CalculateLinearDecay(int effectiveElapsedMs, int durationMs, int maxPoints, int minPoints)
    {
        if (durationMs <= 0)
        {
            return minPoints;
        }

        int clamped = Math.Clamp(effectiveElapsedMs, 0, durationMs);
        double decayed = maxPoints - (((double)clamped / durationMs) * (maxPoints - minPoints));
        return Math.Max(minPoints, (int)Math.Floor(decayed));
    }
}
