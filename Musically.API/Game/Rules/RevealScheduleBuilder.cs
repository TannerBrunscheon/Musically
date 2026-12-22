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
/// [Layer 0] Pre-computed deterministic character reveal plan treating song title and artist letters
/// according to the room's configured <see cref="RevealRulesDto"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record CombinedRevealSchedule(
    string InitialTitleMask,
    string InitialArtistMask,
    IReadOnlyList<RevealStep> Steps)
{
    public IReadOnlyList<RevealStep> GetRevealedAtOrBefore(int elapsedMs) =>
        RevealScheduleBuilder.FilterStepsAtOrBefore(Steps, elapsedMs);

    public string BuildTitleMaskAt(int elapsedMs) =>
        RevealScheduleBuilder.ApplyStepsToMask(InitialTitleMask, Steps, elapsedMs, RevealTarget.Title);

    public string BuildArtistMaskAt(int elapsedMs) =>
        RevealScheduleBuilder.ApplyStepsToMask(InitialArtistMask, Steps, elapsedMs, RevealTarget.Artist);
}

/// <summary>
/// [Layer 0] Builds deterministic progressive character reveal schedules driven by <see cref="RevealRulesDto"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure character reveal schedule rules")]
public static class RevealScheduleBuilder
{
    private const double BaseDurationMs = 30000.0;
    private const double SilenceEndRatio = 4000.0 / BaseDurationMs;
    private const double WeightedEndRatio = 24000.0 / BaseDurationMs;
    private const double RapidEndRatio = 28000.0 / BaseDurationMs;

    private readonly record struct MaskCandidate(int Index, char Char, RevealTarget Target, int FrequencyTier, bool IsWordStart);

    public static CombinedRevealSchedule BuildCombined(
        string? cleanTitle,
        string? artistName,
        int durationMs = 60000,
        Random? rng = null) =>
        BuildCombinedInternal(cleanTitle, artistName, durationMs, rng, rules: null);

    public static CombinedRevealSchedule BuildCombined(
        string? cleanTitle,
        string? artistName,
        int durationMs,
        Random? rng,
        RevealRulesDto rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return BuildCombinedInternal(cleanTitle, artistName, durationMs, rng, rules);
    }

    private static CombinedRevealSchedule BuildCombinedInternal(
        string? cleanTitle,
        string? artistName,
        int durationMs,
        Random? rng,
        RevealRulesDto? rules)
    {
        Random random = rng ?? Random.Shared;
        RevealRulesDto effective = rules ?? new RevealRulesDto();

        (string initialTitleMask, List<MaskCandidate> titleCandidates) =
            BuildMaskAndCandidates(cleanTitle, RevealTarget.Title, effective.ShowWordStructure);
        (string initialArtistMask, List<MaskCandidate> artistCandidates) =
            BuildMaskAndCandidates(artistName, RevealTarget.Artist, effective.ShowWordStructure);

        // Apply RevealTargetMode filter
        switch (effective.RevealTargetMode)
        {
            case RevealTargetMode.TitleOnly:
                artistCandidates.Clear();
                break;
            case RevealTargetMode.ArtistOnly:
                titleCandidates.Clear();
                break;
        }

        List<MaskCandidate> orderedTargets = OrderCandidates(
            titleCandidates,
            artistCandidates,
            effective.RevealOrder,
            effective.RevealTargetMode,
            random);

        // Apply MaxRevealPercent cap (0% => audio-only, zero revealed letters)
        int maxPercent = Math.Clamp(effective.MaxRevealPercent, 0, 100);
        int allowedCount = maxPercent == 0
            ? 0
            : maxPercent == 100
                ? orderedTargets.Count
                : Math.Min(orderedTargets.Count, (int)Math.Round(orderedTargets.Count * (maxPercent / 100.0), MidpointRounding.AwayFromZero));

        if (allowedCount <= 0 || orderedTargets.Count == 0)
        {
            return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, Array.Empty<RevealStep>());
        }

        if (allowedCount < orderedTargets.Count)
        {
            orderedTargets = orderedTargets.Take(allowedCount).ToList();
        }

        int totalAlnum = orderedTargets.Count;
        if (durationMs <= 0)
        {
            RevealStep[] immediateSteps = new RevealStep[totalAlnum];
            for (int i = 0; i < totalAlnum; i++)
            {
                MaskCandidate c = orderedTargets[i];
                immediateSteps[i] = new RevealStep(0, c.Index, c.Char, c.Target);
            }

            return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, immediateSteps);
        }

        (int weightedStartMs, int weightedEndMs, int rapidEndMs) = ComputeTimelineBounds(durationMs, rules);

        int weightedCount = totalAlnum <= 1
            ? 0
            : Math.Min(totalAlnum - 1, Math.Max(1, (int)Math.Round(totalAlnum * 0.75, MidpointRounding.AwayFromZero)));
        int rapidCount = totalAlnum - weightedCount;

        List<RevealStep> steps = new(totalAlnum);

        if (weightedCount == 1)
        {
            int atMs = weightedStartMs + ((weightedEndMs - weightedStartMs) / 2);
            MaskCandidate c = orderedTargets[0];
            steps.Add(new RevealStep(atMs, c.Index, c.Char, c.Target));
        }
        else if (weightedCount > 1)
        {
            int weightedSpan = Math.Max(0, weightedEndMs - weightedStartMs);
            for (int i = 0; i < weightedCount; i++)
            {
                int atMs = weightedStartMs + (int)Math.Round(i * (double)weightedSpan / weightedCount);
                MaskCandidate c = orderedTargets[i];
                steps.Add(new RevealStep(atMs, c.Index, c.Char, c.Target));
            }
        }

        if (rapidCount == 1)
        {
            int atMs = weightedEndMs + ((rapidEndMs - weightedEndMs) / 2);
            MaskCandidate c = orderedTargets[weightedCount];
            steps.Add(new RevealStep(atMs, c.Index, c.Char, c.Target));
        }
        else if (rapidCount > 1)
        {
            int rapidSpan = Math.Max(0, rapidEndMs - weightedEndMs);
            for (int i = 0; i < rapidCount; i++)
            {
                int atMs = weightedEndMs + (int)Math.Round(i * (double)rapidSpan / (rapidCount - 1));
                MaskCandidate c = orderedTargets[weightedCount + i];
                steps.Add(new RevealStep(atMs, c.Index, c.Char, c.Target));
            }
        }

        return new CombinedRevealSchedule(initialTitleMask, initialArtistMask, steps);
    }

    internal static (int WeightedStartMs, int WeightedEndMs, int RapidEndMs) ComputeTimelineBounds(
        int durationMs,
        RevealRulesDto? rules)
    {
        if (rules is null)
        {
            int s = (int)Math.Round(durationMs * SilenceEndRatio);
            int w = (int)Math.Round(durationMs * WeightedEndRatio);
            int r = (int)Math.Round(durationMs * RapidEndRatio);
            return (Math.Clamp(s, 0, durationMs), Math.Clamp(w, s, durationMs), Math.Clamp(r, w, durationMs));
        }

        double trackScale = durationMs < 60000 ? durationMs / 60000.0 : 1.0;
        int silenceMs = (int)Math.Round(Math.Max(0, rules.InitialSilenceSeconds) * 1000 * trackScale);
        int bufferMs = (int)Math.Round(Math.Max(0, rules.FinalRevealBufferSeconds) * 1000 * trackScale);

        if (silenceMs + bufferMs >= durationMs && (silenceMs + bufferMs) > 0)
        {
            double scale = durationMs / (double)(silenceMs + bufferMs);
            silenceMs = (int)Math.Floor(silenceMs * scale);
            bufferMs = Math.Max(0, durationMs - silenceMs);
        }

        int weightedStartMs = Math.Clamp(silenceMs, 0, durationMs);
        int rapidEndMs = Math.Clamp(durationMs - bufferMs, weightedStartMs, durationMs);
        int activeSpan = Math.Max(0, rapidEndMs - weightedStartMs);
        int weightedEndMs = weightedStartMs + (int)Math.Round(activeSpan * 0.80, MidpointRounding.AwayFromZero);
        weightedEndMs = Math.Clamp(weightedEndMs, weightedStartMs, rapidEndMs);

        return (weightedStartMs, weightedEndMs, rapidEndMs);
    }

    private static List<MaskCandidate> OrderCandidates(
        List<MaskCandidate> titleCandidates,
        List<MaskCandidate> artistCandidates,
        RevealOrder order,
        RevealTargetMode targetMode,
        Random random)
    {
        if (targetMode == RevealTargetMode.SeparateBalancedPools)
        {
            List<MaskCandidate> orderedTitle = OrderSinglePool(titleCandidates, order, random);
            List<MaskCandidate> orderedArtist = OrderSinglePool(artistCandidates, order, random);
            List<MaskCandidate> interleaved = new(orderedTitle.Count + orderedArtist.Count);
            int max = Math.Max(orderedTitle.Count, orderedArtist.Count);
            for (int i = 0; i < max; i++)
            {
                if (i < orderedTitle.Count)
                {
                    interleaved.Add(orderedTitle[i]);
                }

                if (i < orderedArtist.Count)
                {
                    interleaved.Add(orderedArtist[i]);
                }
            }

            return interleaved;
        }

        List<MaskCandidate> combined = new(titleCandidates.Count + artistCandidates.Count);
        combined.AddRange(titleCandidates);
        combined.AddRange(artistCandidates);
        return OrderSinglePool(combined, order, random);
    }

    private static List<MaskCandidate> OrderSinglePool(
        List<MaskCandidate> pool,
        RevealOrder order,
        Random random)
    {
        if (pool.Count <= 1)
        {
            return [.. pool];
        }

        return order switch
        {
            RevealOrder.CommonFirst => OrderByTiers(pool, descending: true, random),
            RevealOrder.Random => ShuffledCopy(pool, random),
            RevealOrder.WordStartsFirst => OrderWordStartsFirst(pool, random),
            RevealOrder.LeftToRight => pool.OrderBy(c => c.Index).ThenBy(c => c.Target).ToList(),
            _ => OrderByTiers(pool, descending: false, random)
        };
    }

    private static List<MaskCandidate> OrderByTiers(List<MaskCandidate> pool, bool descending, Random random)
    {
        List<MaskCandidate> low = [];
        List<MaskCandidate> med = [];
        List<MaskCandidate> high = [];
        foreach (MaskCandidate c in pool)
        {
            if (c.FrequencyTier == 0)
            {
                low.Add(c);
            }
            else if (c.FrequencyTier == 1)
            {
                med.Add(c);
            }
            else
            {
                high.Add(c);
            }
        }

        Shuffle(low, random);
        Shuffle(med, random);
        Shuffle(high, random);

        List<MaskCandidate> result = new(pool.Count);
        if (descending)
        {
            result.AddRange(high);
            result.AddRange(med);
            result.AddRange(low);
        }
        else
        {
            result.AddRange(low);
            result.AddRange(med);
            result.AddRange(high);
        }

        return result;
    }

    private static List<MaskCandidate> OrderWordStartsFirst(List<MaskCandidate> pool, Random random)
    {
        List<MaskCandidate> starts = pool.Where(c => c.IsWordStart).ToList();
        List<MaskCandidate> rest = pool.Where(c => !c.IsWordStart).ToList();
        Shuffle(starts, random);
        Shuffle(rest, random);
        starts.AddRange(rest);
        return starts;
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

    private static (string InitialMask, List<MaskCandidate> Candidates) BuildMaskAndCandidates(
        string? text,
        RevealTarget target,
        ShowWordStructure wordStructure)
    {
        List<MaskCandidate> candidates = [];
        if (string.IsNullOrEmpty(text))
        {
            return (string.Empty, candidates);
        }

        if (wordStructure == ShowWordStructure.HiddenBoundaries)
        {
            StringBuilder compact = new(text.Length);
            bool prevWasAlnum = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsLetterOrDigit(c))
                {
                    int compactIdx = compact.Length;
                    compact.Append('_');
                    candidates.Add(new MaskCandidate(compactIdx, c, target, GetFrequencyTier(c), IsWordStart: !prevWasAlnum));
                    prevWasAlnum = true;
                }
                else
                {
                    prevWasAlnum = false;
                }
            }

            return (compact.ToString(), candidates);
        }

        char[] maskChars = new char[text.Length];
        bool inWord = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetterOrDigit(c))
            {
                maskChars[i] = '_';
                candidates.Add(new MaskCandidate(i, c, target, GetFrequencyTier(c), IsWordStart: !inWord));
                inWord = true;
            }
            else if (wordStructure == ShowWordStructure.WordLengthsOnly && !char.IsWhiteSpace(c))
            {
                maskChars[i] = '_';
            }
            else
            {
                maskChars[i] = c;
                inWord = false;
            }
        }

        return (new string(maskChars), candidates);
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

    private static List<MaskCandidate> ShuffledCopy(List<MaskCandidate> source, Random random)
    {
        List<MaskCandidate> copy = [.. source];
        Shuffle(copy, random);
        return copy;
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
