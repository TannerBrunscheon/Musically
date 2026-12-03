using System.Globalization;
using System.Text;

namespace Musically.API.Game;

/// <summary>
/// A single scheduled character reveal at a round-relative timestamp.
/// </summary>
public sealed record RevealStep(int AtMs, int Index, char Char);

/// <summary>
/// Pre-computed deterministic character reveal plan for a round.
/// </summary>
public sealed record RevealSchedule(string InitialMask, IReadOnlyList<RevealStep> Steps)
{
    /// <summary>
    /// Returns all reveal steps scheduled at or before <paramref name="elapsedMs"/>.
    /// </summary>
    public IReadOnlyList<RevealStep> GetRevealedAtOrBefore(int elapsedMs)
    {
        if (elapsedMs < 0 || Steps.Count == 0)
        {
            return Array.Empty<RevealStep>();
        }

        List<RevealStep> result = [];
        for (int i = 0; i < Steps.Count; i++)
        {
            if (Steps[i].AtMs <= elapsedMs)
            {
                result.Add(Steps[i]);
            }
            else
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Reconstructs the display mask at <paramref name="elapsedMs"/> by applying all steps at or before that timestamp.
    /// </summary>
    public string BuildMaskAt(int elapsedMs)
    {
        if (elapsedMs < 0 || Steps.Count == 0)
        {
            return InitialMask;
        }

        char[] chars = InitialMask.ToCharArray();
        for (int i = 0; i < Steps.Count; i++)
        {
            RevealStep step = Steps[i];
            if (step.AtMs > elapsedMs)
            {
                break;
            }

            if ((uint)step.Index < (uint)chars.Length)
            {
                chars[step.Index] = step.Char;
            }
        }

        return new string(chars);
    }
}

/// <summary>
/// Builds a deterministic, low-frequency-first progressive character reveal schedule.
/// </summary>
public static class RevealScheduleBuilder
{
    private const double DefaultDurationMs = 30000.0;
    private const double SilenceEndRatio = 4000.0 / DefaultDurationMs;
    private const double WeightedEndRatio = 24000.0 / DefaultDurationMs;
    private const double RapidEndRatio = 28000.0 / DefaultDurationMs;

    /// <summary>
    /// Builds a reveal schedule for <paramref name="cleanTitle"/> across <paramref name="durationMs"/>.
    /// </summary>
    public static RevealSchedule Build(string? cleanTitle, int durationMs = 30000, Random? rng = null)
    {
        if (string.IsNullOrEmpty(cleanTitle))
        {
            return new RevealSchedule(string.Empty, Array.Empty<RevealStep>());
        }

        Random random = rng ?? Random.Shared;
        char[] maskChars = new char[cleanTitle.Length];

        List<(int Index, char Char, int Tier)> lowFreqTier = [];
        List<(int Index, char Char, int Tier)> mediumFreqTier = [];
        List<(int Index, char Char, int Tier)> highFreqTier = [];

        for (int i = 0; i < cleanTitle.Length; i++)
        {
            char c = cleanTitle[i];
            if (char.IsLetterOrDigit(c))
            {
                maskChars[i] = '_';
                int tier = GetFrequencyTier(c);
                if (tier == 0)
                {
                    lowFreqTier.Add((i, c, tier));
                }
                else if (tier == 1)
                {
                    mediumFreqTier.Add((i, c, tier));
                }
                else
                {
                    highFreqTier.Add((i, c, tier));
                }
            }
            else
            {
                maskChars[i] = c;
            }
        }

        string initialMask = new(maskChars);
        int totalAlnum = lowFreqTier.Count + mediumFreqTier.Count + highFreqTier.Count;
        if (totalAlnum == 0)
        {
            return new RevealSchedule(initialMask, Array.Empty<RevealStep>());
        }

        Shuffle(lowFreqTier, random);
        Shuffle(mediumFreqTier, random);
        Shuffle(highFreqTier, random);

        List<(int Index, char Char, int Tier)> orderedTargets = new(totalAlnum);
        orderedTargets.AddRange(lowFreqTier);
        orderedTargets.AddRange(mediumFreqTier);
        orderedTargets.AddRange(highFreqTier);

        if (durationMs <= 0)
        {
            RevealStep[] immediateSteps = new RevealStep[totalAlnum];
            for (int i = 0; i < totalAlnum; i++)
            {
                immediateSteps[i] = new RevealStep(0, orderedTargets[i].Index, orderedTargets[i].Char);
            }

            return new RevealSchedule(initialMask, immediateSteps);
        }

        int weightedStartMs = (int)Math.Round(durationMs * SilenceEndRatio);
        int weightedEndMs = (int)Math.Round(durationMs * WeightedEndRatio);
        int rapidEndMs = (int)Math.Round(durationMs * RapidEndRatio);

        // Guard 1-2 char titles cleanly:
        // - 1-char title: 0 in weighted window (avoid instant full reveal), 1 in rapid window.
        // - >=2 chars: ~75% in weighted window, always keeping at least 1 character for rapid completion.
        int weightedCount = totalAlnum <= 1
            ? 0
            : Math.Min(totalAlnum - 1, Math.Max(1, (int)Math.Round(totalAlnum * 0.75, MidpointRounding.AwayFromZero)));
        int rapidCount = totalAlnum - weightedCount;

        List<RevealStep> steps = new(totalAlnum);

        if (weightedCount == 1)
        {
            int atMs = weightedStartMs + ((weightedEndMs - weightedStartMs) / 2);
            steps.Add(new RevealStep(atMs, orderedTargets[0].Index, orderedTargets[0].Char));
        }
        else if (weightedCount > 1)
        {
            int weightedSpan = weightedEndMs - weightedStartMs;
            for (int i = 0; i < weightedCount; i++)
            {
                int atMs = weightedStartMs + (int)Math.Round(i * (double)weightedSpan / weightedCount);
                steps.Add(new RevealStep(atMs, orderedTargets[i].Index, orderedTargets[i].Char));
            }
        }

        if (rapidCount == 1)
        {
            int atMs = weightedEndMs + ((rapidEndMs - weightedEndMs) / 2);
            steps.Add(new RevealStep(atMs, orderedTargets[weightedCount].Index, orderedTargets[weightedCount].Char));
        }
        else if (rapidCount > 1)
        {
            int rapidSpan = rapidEndMs - weightedEndMs;
            for (int i = 0; i < rapidCount; i++)
            {
                int atMs = weightedEndMs + (int)Math.Round(i * (double)rapidSpan / (rapidCount - 1));
                int targetIndex = weightedCount + i;
                steps.Add(new RevealStep(atMs, orderedTargets[targetIndex].Index, orderedTargets[targetIndex].Char));
            }
        }

        return new RevealSchedule(initialMask, steps);
    }

    private static int GetFrequencyTier(char c)
    {
        if (char.IsAsciiDigit(c) || char.IsDigit(c))
        {
            return 0;
        }

        char normalized = StripDiacriticToUpperAscii(c);
        return normalized switch
        {
            'Q' or 'Z' or 'X' or 'J' or 'K' or 'V' or 'W' or 'Y' => 0,
            'E' or 'T' or 'A' or 'O' or 'I' or 'N' or 'S' => 2,
            _ => 1
        };
    }

    private static char StripDiacriticToUpperAscii(char c)
    {
        string decomposed = c.ToString().Normalize(NormalizationForm.FormD);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                return char.ToUpperInvariant(ch);
            }
        }

        return char.ToUpperInvariant(c);
    }

    private static void Shuffle<T>(List<T> items, Random random)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int swapIndex = random.Next(i + 1);
            (items[i], items[swapIndex]) = (items[swapIndex], items[i]);
        }
    }
}
