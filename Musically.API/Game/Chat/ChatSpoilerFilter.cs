using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Chat;

/// <summary>
/// [Layer 0] Pure anti-spoiler filter for public Room Chat.
/// Always applies forgiving <see cref="GuessMatcher"/> + <see cref="TitleSanitizer"/> rules
/// independent of the room's configured <see cref="MatchingRulesDto"/> strictness.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure forgiving anti-spoiler filter for public room chat")]
public static class ChatSpoilerFilter
{
    private const int MinSubstringTargetLength = 4;

    private static readonly MatchingRulesDto ForgivingRules = new(
        RequiredTargets: RequiredTargets.TitleAndArtist,
        WrongGuessCooldownMs: 0,
        MaxGuessesPerSong: null,
        TypoTolerance: TypoTolerance.Forgiving,
        IgnoreLeadingThe: true,
        AllowAmpersandSwap: true,
        RequireFeaturedArtist: false,
        StripEditionTags: true);

    /// <summary>
    /// Returns the spoiler category (<c>"title"</c>, <c>"artist"</c>, or <c>"theme"</c>) if the
    /// public chat message reveals an active song or hidden theme answer; otherwise <c>null</c>.
    /// </summary>
    public static string? DetectSpoiler(
        string messageText,
        bool isActiveSongPhase,
        string? activeTitle,
        string? activeArtist,
        string? hiddenThemeAnswer)
    {
        if (string.IsNullOrWhiteSpace(messageText))
        {
            return null;
        }

        if (isActiveSongPhase)
        {
            string? sanitizedTitle = string.IsNullOrWhiteSpace(activeTitle)
                ? null
                : TitleSanitizer.Sanitize(activeTitle);
            if (!string.IsNullOrWhiteSpace(sanitizedTitle) &&
                ContainsSpoilerMatch(messageText, sanitizedTitle, isArtist: false))
            {
                return "title";
            }

            if (!string.IsNullOrWhiteSpace(activeArtist) &&
                ContainsSpoilerMatch(messageText, activeArtist, isArtist: true))
            {
                return "artist";
            }
        }

        if (!string.IsNullOrWhiteSpace(hiddenThemeAnswer) &&
            ContainsSpoilerMatch(messageText, hiddenThemeAnswer, isArtist: false))
        {
            return "theme";
        }

        return null;
    }

    private static bool ContainsSpoilerMatch(string messageText, string target, bool isArtist)
    {
        if (isArtist
            ? GuessMatcher.IsArtistMatch(messageText, target, ForgivingRules)
            : GuessMatcher.IsMatch(messageText, target, ForgivingRules))
        {
            return true;
        }

        string normalizedMessage = GuessMatcher.Normalize(messageText);
        if (normalizedMessage.Length == 0)
        {
            return false;
        }

        string[] messageWords = normalizedMessage.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (messageWords.Length <= 1)
        {
            return false;
        }

        foreach (string candidate in SplitCandidates(target, isArtist))
        {
            string normalizedTarget = GuessMatcher.Normalize(candidate);
            if (normalizedTarget.Length < MinSubstringTargetLength)
            {
                continue;
            }

            int targetWordCount = normalizedTarget.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            int minWindow = Math.Max(1, targetWordCount - 1);
            int maxWindow = Math.Min(messageWords.Length, targetWordCount + 1);

            for (int window = minWindow; window <= maxWindow; window++)
            {
                for (int start = 0; start <= messageWords.Length - window; start++)
                {
                    string slice = string.Join(' ', messageWords, start, window);
                    if (GuessMatcher.IsMatch(slice, candidate, ForgivingRules))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> SplitCandidates(string target, bool isArtist)
    {
        yield return target;
        if (!isArtist)
        {
            yield break;
        }

        string[] parts = target.Split(
            [",", " feat. ", " ft. ", " featuring ", " & ", " and "],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length <= 1)
        {
            yield break;
        }

        foreach (string part in parts)
        {
            if (part.Length > 0)
            {
                yield return part;
            }
        }
    }
}
