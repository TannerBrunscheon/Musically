namespace Musically.API.Game;

/// <summary>
/// Pure decay score calculator for round solves.
/// </summary>
public static class ScoreCalculator
{
    public const int MaxPoints = 1000;
    public const int MinPoints = 150;

    /// <summary>
    /// Computes points awarded for a solve at <paramref name="effectiveElapsedMs"/>
    /// within a round of <paramref name="durationMs"/>.
    /// </summary>
    public static int CalculatePoints(int effectiveElapsedMs, int durationMs)
    {
        if (durationMs <= 0)
        {
            return MinPoints;
        }

        int clamped = Math.Clamp(effectiveElapsedMs, 0, durationMs);
        double decayed = MaxPoints - (((double)clamped / durationMs) * (MaxPoints - MinPoints));
        return Math.Max(MinPoints, (int)Math.Floor(decayed));
    }
}
