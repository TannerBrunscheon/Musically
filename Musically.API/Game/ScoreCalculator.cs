namespace Musically.API.Game;

/// <summary>
/// Pure decay score calculator for round solves.
/// </summary>
public static class ScoreCalculator
{
    public const int MaxPoints = 1000;
    public const int MinPoints = 150;
    public const int MaxPointsPerPart = 500;
    public const int MinPointsPerPart = 75;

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
