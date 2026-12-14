using System.Globalization;
using System.Text;
using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] A single scheduled character reveal at a round-relative timestamp.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RevealStep(int AtMs, int Index, char Char, RevealTarget Target = RevealTarget.Title);

/// <summary>
/// [Layer 0] Pre-computed deterministic character reveal plan for a single target string.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RevealSchedule(string InitialMask, IReadOnlyList<RevealStep> Steps)
{
    /// <summary>
    /// Returns all reveal steps scheduled at or before <paramref name="elapsedMs"/>.
    /// </summary>
    public IReadOnlyList<RevealStep> GetRevealedAtOrBefore(int elapsedMs) =>
        RevealScheduleBuilder.FilterStepsAtOrBefore(Steps, elapsedMs);

    /// <summary>
    /// Reconstructs the display mask at <paramref name="elapsedMs"/> by applying all steps at or before that timestamp.
    /// </summary>
    public string BuildMaskAt(int elapsedMs) =>
        RevealScheduleBuilder.ApplyStepsToMask(InitialMask, Steps, elapsedMs, targetFilter: null);
}

/// <summary>
/// [Layer 0] Pre-computed deterministic character reveal plan treating song title and artist letters
/// as one unified frequency-tiered bag across the round timeline.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record CombinedRevealSchedule(
    string InitialTitleMask,
    string InitialArtistMask,
    IReadOnlyList<RevealStep> Steps)
{
    /// <summary>
    /// Returns all reveal steps scheduled at or before <paramref name="elapsedMs"/>.
    /// </summary>
    public IReadOnlyList<RevealStep> GetRevealedAtOrBefore(int elapsedMs) =>
        RevealScheduleBuilder.FilterStepsAtOrBefore(Steps, elapsedMs);

    /// <summary>
    /// Reconstructs the song title mask at <paramref name="elapsedMs"/>.
    /// </summary>
    public string BuildTitleMaskAt(int elapsedMs) =>
        RevealScheduleBuilder.ApplyStepsToMask(InitialTitleMask, Steps, elapsedMs, RevealTarget.Title);

    /// <summary>
    /// Reconstructs the artist mask at <paramref name="elapsedMs"/>.
    /// </summary>
    public string BuildArtistMaskAt(int elapsedMs) =>
        RevealScheduleBuilder.ApplyStepsToMask(InitialArtistMask, Steps, elapsedMs, RevealTarget.Artist);
}

/// <summary>
/// [Layer 0] Builds deterministic, low-frequency-first progressive character reveal schedules.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure character reveal schedule rules")]
public static class RevealScheduleBuilder
{
    private const double BaseDurationMs = 30000.0;
    private const double SilenceEndRatio = 4000.0 / BaseDurationMs;
    private const double WeightedEndRatio = 24000.0 / BaseDurationMs;
    private const double RapidEndRatio = 28000.0 / BaseDurationMs;

    /// <summary>
    /// Builds a reveal schedule for <paramref name="cleanTitle"/> across <paramref name="durationMs"/>.
    /// </summary>
    public static RevealSchedule Build(string? cleanTitle, int durationMs = 60000, Random? rng = null)
    {
        CombinedRevealSchedule combined = BuildCombined(cleanTitle, artistName: null, durationMs, rng);
        return new RevealSchedule(combined.InitialTitleMask, combined.Steps);
    }

    /// <summary>
    /// Builds a unified reveal schedule across both <paramref name="cleanTitle"/> and
    /// <paramref name="artistName"/>, pooling their characters into one shared frequency-tiered bag.
    /// </summary>
    public static CombinedRevealSchedule BuildCombined(
        string? cleanTitle,
        string? artistName,
        int durationMs = 60000,
        Random? rng = null)
    {
        Random random = rng ?? Random.Shared;

        List<(int Index, char Char, RevealTarget Target)> lowFreqTier = [];
        List<(int Index, char Char, RevealTarget Target)> mediumFreqTier = [];
        List<(int Index, char Char, RevealTarget Target)> highFreqTier = [];

        string initialTitleMask = CollectMaskedCharacters(cleanTitle, RevealTarget.Title, lowFreqTier, mediumFreqTier, highFreqTier);
        string initialArtistMask = CollectMaskedCharacters(artistName, RevealTarget.Artist, lowFreqTier, mediumFreqTier, highFreqTier);

        int totalAlnum = lowFreqTier.Count + mediumFreqTier.Count + highFreqTier.Count;
        if (totalAlnum == 0)
        {
            return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, Array.Empty<RevealStep>());
        }

        Shuffle(lowFreqTier, random);
        Shuffle(mediumFreqTier, random);
        Shuffle(highFreqTier, random);

        List<(int Index, char Char, RevealTarget Target)> orderedTargets = new(totalAlnum);
        orderedTargets.AddRange(lowFreqTier);
        orderedTargets.AddRange(mediumFreqTier);
        orderedTargets.AddRange(highFreqTier);

        if (durationMs <= 0)
        {
            RevealStep[] immediateSteps = new RevealStep[totalAlnum];
            for (int i = 0; i < totalAlnum; i++)
            {
                (int idx, char ch, RevealTarget target) = orderedTargets[i];
                immediateSteps[i] = new RevealStep(0, idx, ch, target);
            }

            return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, immediateSteps);
        }

        int weightedStartMs = (int)Math.Round(durationMs * SilenceEndRatio);
        int weightedEndMs = (int)Math.Round(durationMs * WeightedEndRatio);
        int rapidEndMs = (int)Math.Round(durationMs * RapidEndRatio);

        // Guard 1-2 char targets cleanly:
        // - 1-char total: 0 in weighted window (avoid instant full reveal), 1 in rapid window.
        // - >=2 chars: ~75% in weighted window, always keeping at least 1 character for rapid completion.
        int weightedCount = totalAlnum <= 1
            ? 0
            : Math.Min(totalAlnum - 1, Math.Max(1, (int)Math.Round(totalAlnum * 0.75, MidpointRounding.AwayFromZero)));
        int rapidCount = totalAlnum - weightedCount;

        List<RevealStep> steps = new(totalAlnum);

        if (weightedCount == 1)
        {
            int atMs = weightedStartMs + ((weightedEndMs - weightedStartMs) / 2);
            (int idx, char ch, RevealTarget target) = orderedTargets[0];
            steps.Add(new RevealStep(atMs, idx, ch, target));
        }
        else if (weightedCount > 1)
        {
            int weightedSpan = weightedEndMs - weightedStartMs;
            for (int i = 0; i < weightedCount; i++)
            {
                int atMs = weightedStartMs + (int)Math.Round(i * (double)weightedSpan / weightedCount);
                (int idx, char ch, RevealTarget target) = orderedTargets[i];
                steps.Add(new RevealStep(atMs, idx, ch, target));
            }
        }

        if (rapidCount == 1)
        {
            int atMs = weightedEndMs + ((rapidEndMs - weightedEndMs) / 2);
            (int idx, char ch, RevealTarget target) = orderedTargets[weightedCount];
            steps.Add(new RevealStep(atMs, idx, ch, target));
        }
        else if (rapidCount > 1)
        {
            int rapidSpan = rapidEndMs - weightedEndMs;
            for (int i = 0; i < rapidCount; i++)
            {
                int atMs = weightedEndMs + (int)Math.Round(i * (double)rapidSpan / (rapidCount - 1));
                (int idx, char ch, RevealTarget target) = orderedTargets[weightedCount + i];
                steps.Add(new RevealStep(atMs, idx, ch, target));
            }
        }

        return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, steps);
    }

    internal static IReadOnlyList<RevealStep> FilterStepsAtOrBefore(IReadOnlyList<RevealStep> steps, int elapsedMs)
    {
        if (elapsedMs < 0 || steps.Count == 0)
        {
            return Array.Empty<RevealStep>();
        }

        List<RevealStep> result = [];
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i].AtMs <= elapsedMs)
            {
                result.Add(steps[i]);
            }
            else
            {
                break;
            }
        }

        return result;
    }

    internal static string ApplyStepsToMask(
        string initialMask,
        IReadOnlyList<RevealStep> steps,
        int elapsedMs,
        RevealTarget? targetFilter)
    {
        if (elapsedMs < 0 || steps.Count == 0 || string.IsNullOrEmpty(initialMask))
        {
            return initialMask;
        }

        char[] chars = initialMask.ToCharArray();
        for (int i = 0; i < steps.Count; i++)
        {
            RevealStep step = steps[i];
            if (step.AtMs > elapsedMs)
            {
                break;
            }

            if (targetFilter.HasValue && step.Target != targetFilter.Value)
            {
                continue;
            }

            if ((uint)step.Index < (uint)chars.Length)
            {
                chars[step.Index] = step.Char;
            }
        }

        return new string(chars);
    }

    private static string CollectMaskedCharacters(
        string? text,
        RevealTarget target,
        List<(int Index, char Char, RevealTarget Target)> lowFreqTier,
        List<(int Index, char Char, RevealTarget Target)> mediumFreqTier,
        List<(int Index, char Char, RevealTarget Target)> highFreqTier)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        char[] maskChars = new char[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetterOrDigit(c))
            {
                maskChars[i] = '_';
                int tier = GetFrequencyTier(c);
                if (tier == 0)
                {
                    lowFreqTier.Add((i, c, target));
                }
                else if (tier == 1)
                {
                    mediumFreqTier.Add((i, c, target));
                }
                else
                {
                    highFreqTier.Add((i, c, target));
                }
            }
            else
            {
                maskChars[i] = c;
            }
        }

        return new string(maskChars);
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
