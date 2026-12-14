using System.Text.RegularExpressions;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Pure helper that strips trailing edition/version tags from raw track titles
/// while preserving featured artist credits and core song titles that legitimately contain hyphens or parentheses.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure track title sanitization rules")]
public static partial class TitleSanitizer
{
    [GeneratedRegex(
        @"\b(?:remaster(?:ed|ing|s)?|radio edit|version|live|deluxe|bonus)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TagKeywordRegex();

    [GeneratedRegex(@"\s+-\s+", RegexOptions.CultureInvariant)]
    private static partial Regex HyphenSeparatorRegex();

    /// <summary>
    /// Iteratively removes trailing parenthetical/bracketed tags and trailing hyphenated suffixes
    /// matching known metadata tag keywords.
    /// </summary>
    public static string Sanitize(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return string.Empty;
        }

        string current = rawTitle.Trim();

        while (current.Length > 0)
        {
            if (TryStripTrailingBracketedTag(current, out string withoutBracketTag))
            {
                current = withoutBracketTag;
                continue;
            }

            if (TryStripTrailingHyphenTag(current, out string withoutHyphenTag))
            {
                current = withoutHyphenTag;
                continue;
            }

            break;
        }

        return current.Trim();
    }

    private static bool TryStripTrailingBracketedTag(string title, out string result)
    {
        result = title;
        char closing = title[^1];
        char opening = closing switch
        {
            ')' => '(',
            ']' => '[',
            _ => '\0'
        };

        if (opening == '\0')
        {
            return false;
        }

        int depth = 0;
        int openIndex = -1;
        for (int i = title.Length - 1; i >= 0; i--)
        {
            char c = title[i];
            if (c == closing)
            {
                depth++;
            }
            else if (c == opening)
            {
                depth--;
                if (depth == 0)
                {
                    openIndex = i;
                    break;
                }
            }
        }

        if (openIndex < 0)
        {
            return false;
        }

        string before = title[..openIndex].TrimEnd();
        if (before.Length == 0)
        {
            return false;
        }

        string inner = title[(openIndex + 1)..^1];
        if (!TagKeywordRegex().IsMatch(inner))
        {
            return false;
        }

        result = before;
        return true;
    }

    private static bool TryStripTrailingHyphenTag(string title, out string result)
    {
        result = title;

        MatchCollection matches = HyphenSeparatorRegex().Matches(title);
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            Match match = matches[i];
            if (!IsTopLevelIndex(title, match.Index))
            {
                continue;
            }

            string before = title[..match.Index].TrimEnd();
            if (before.Length == 0)
            {
                return false;
            }

            string suffix = title[(match.Index + match.Length)..];
            if (TagKeywordRegex().IsMatch(suffix))
            {
                result = before;
                return true;
            }

            // Only the outermost trailing top-level hyphen suffix is a candidate;
            // if it is not a tag, preserve the core title.
            return false;
        }

        return false;
    }

    private static bool IsTopLevelIndex(string text, int index)
    {
        int parenDepth = 0;
        int bracketDepth = 0;

        for (int i = 0; i < index; i++)
        {
            switch (text[i])
            {
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                    }
                    break;
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    if (bracketDepth > 0)
                    {
                        bracketDepth--;
                    }
                    break;
            }
        }

        return (parenDepth == 0) && (bracketDepth == 0);
    }
}
