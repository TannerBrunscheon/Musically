using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure guess normalizer and Damerau-Levenshtein fuzzy matcher for song title and artist guesses.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure fuzzy guess matching rules")]
public static partial class GuessMatcher
{
    [GeneratedRegex(@"\s*(?:,|feat\.|ft\.|featuring)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistCollaborationSplitRegex();

    /// <summary>
    /// Normalizes a guess or target title/artist: lowercases, strips FormD diacritic non-spacing marks,
    /// removes specified punctuation (', ., !, ?, -, &amp;, ,, :, $), collapses whitespace, and trims.
    /// </summary>
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string decomposed = input.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);
        bool pendingSpace = false;

        foreach (char rawChar in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(rawChar) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(rawChar))
            {
                if (builder.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (IsStrippedPunctuation(rawChar))
            {
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(char.ToLowerInvariant(rawChar));
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Evaluates whether <paramref name="guess"/> matches <paramref name="cleanTitle"/>
    /// using normalized Damerau-Levenshtein distance against both space-collapsed and space-stripped
    /// forms of the full title and the title without a leading "the ".
    /// </summary>
    public static bool IsMatch(string? guess, string? cleanTitle)
    {
        if (IsSingleMatch(guess, cleanTitle))
        {
            return true;
        }

        // Allow players to type "and" in place of "&" (e.g. "glass and cedar" for "glass & cedar").
        if (guess is not null && cleanTitle is not null &&
            (guess.Contains('&') || cleanTitle.Contains('&')))
        {
            string expandedGuess = guess.Replace("&", " and ", StringComparison.Ordinal);
            string expandedTarget = cleanTitle.Replace("&", " and ", StringComparison.Ordinal);
            return IsSingleMatch(expandedGuess, expandedTarget);
        }

        return false;
    }

    private static bool IsSingleMatch(string? guess, string? cleanTitle)
    {
        string normGuess = Normalize(guess);
        string normTarget = Normalize(cleanTitle);

        if (normGuess.Length == 0 || normTarget.Length == 0)
        {
            return false;
        }

        string compactGuess = normGuess.Replace(" ", string.Empty, StringComparison.Ordinal);

        if (MatchesCandidate(normGuess, compactGuess, normTarget))
        {
            return true;
        }

        if (normTarget.StartsWith("the ", StringComparison.Ordinal) && normTarget.Length > 4)
        {
            string normTargetWithoutThe = normTarget[4..];
            if (MatchesCandidate(normGuess, compactGuess, normTargetWithoutThe))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Evaluates whether <paramref name="guess"/> matches the full <paramref name="artistName"/>
    /// or any individually credited featured/comma-separated artist (while keeping "&amp;" band names intact).
    /// </summary>
    public static bool IsArtistMatch(string? guess, string? artistName)
    {
        if (string.IsNullOrWhiteSpace(guess) || string.IsNullOrWhiteSpace(artistName))
        {
            return false;
        }

        if (IsMatch(guess, artistName))
        {
            return true;
        }

        string[] segments = ArtistCollaborationSplitRegex().Split(artistName);
        if (segments.Length <= 1)
        {
            return false;
        }

        foreach (string segment in segments)
        {
            string trimmed = segment.Trim();
            if (trimmed.Length > 0 && IsMatch(guess, trimmed))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Computes the true Damerau-Levenshtein edit distance (insertions, deletions,
    /// substitutions, and adjacent transpositions) between two strings.
    /// </summary>
    public static int DamerauLevenshtein(string source, string target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        int m = source.Length;
        int n = target.Length;

        if (m == 0)
        {
            return n;
        }

        if (n == 0)
        {
            return m;
        }

        int maxDist = m + n;
        int stride = n + 2;
        int[] matrix = new int[(m + 2) * stride];

        matrix[0] = maxDist;
        for (int i = 0; i <= m; i++)
        {
            matrix[(i + 1) * stride] = maxDist;
            matrix[((i + 1) * stride) + 1] = i;
        }

        for (int j = 0; j <= n; j++)
        {
            matrix[j + 1] = maxDist;
            matrix[stride + j + 1] = j;
        }

        Dictionary<char, int> lastRowByChar = new(m);

        for (int i = 1; i <= m; i++)
        {
            int lastMatchCol = 0;
            char sourceChar = source[i - 1];

            for (int j = 1; j <= n; j++)
            {
                char targetChar = target[j - 1];
                int lastRow = lastRowByChar.GetValueOrDefault(targetChar, 0);
                int lastCol = lastMatchCol;
                int cost = sourceChar == targetChar ? 0 : 1;

                if (cost == 0)
                {
                    lastMatchCol = j;
                }

                int substitute = matrix[(i * stride) + j] + cost;
                int insert = matrix[((i + 1) * stride) + j] + 1;
                int delete = matrix[(i * stride) + j + 1] + 1;
                int transpose = matrix[(lastRow * stride) + lastCol]
                    + (i - lastRow - 1)
                    + 1
                    + (j - lastCol - 1);

                matrix[((i + 1) * stride) + j + 1] = Math.Min(
                    Math.Min(substitute, insert),
                    Math.Min(delete, transpose));
            }

            lastRowByChar[sourceChar] = i;
        }

        return matrix[((m + 1) * stride) + n + 1];
    }

    private static bool MatchesCandidate(string normGuess, string compactGuess, string candidateTarget)
    {
        if (DamerauLevenshtein(normGuess, candidateTarget) <= GetMaxAllowedDistance(candidateTarget.Length))
        {
            return true;
        }

        string compactTarget = candidateTarget.Replace(" ", string.Empty, StringComparison.Ordinal);
        return DamerauLevenshtein(compactGuess, compactTarget) <= GetMaxAllowedDistance(compactTarget.Length);
    }

    private static int GetMaxAllowedDistance(int normalizedTargetLength) =>
        normalizedTargetLength switch
        {
            <= 4 => 0,
            <= 9 => 1,
            _ => 2
        };

    private static bool IsStrippedPunctuation(char c) =>
        c is '\'' or '.' or '!' or '?' or '-' or '&' or ',' or ':' or '$';
}
