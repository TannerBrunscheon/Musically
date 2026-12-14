using Musically.API.Contracts;
using Musically.API.Music;
using Musically.API.Music.Local;

namespace Musically.LoadTest;

public sealed record ResolvedDemoAnswer(string CleanTitle, string ArtistName);

public static class DemoTrackMaskResolver
{
    private static readonly IReadOnlyDictionary<Guid, ResolvedDemoAnswer> AnswersByTrackId =
        LocalDemoTrackCatalog.Tracks.ToDictionary(
            t => t.TrackId,
            t => new ResolvedDemoAnswer(t.CleanTitle, t.ArtistName));

    private static readonly IReadOnlyList<(string TitleShape, string ArtistShape, ResolvedDemoAnswer Answer)> AnswersByMaskShape =
        LocalDemoTrackCatalog.Tracks
            .Select(t => (MaskShape(t.CleanTitle), MaskShape(t.ArtistName), new ResolvedDemoAnswer(t.CleanTitle, t.ArtistName)))
            .ToArray();

    public static ResolvedDemoAnswer? TryResolveFromPlaybackUri(string? playbackUri)
    {
        if (string.IsNullOrWhiteSpace(playbackUri))
        {
            return null;
        }

        string lastSegment = playbackUri.Trim().TrimEnd('/').Split('/').LastOrDefault() ?? string.Empty;
        return Guid.TryParse(lastSegment, out Guid trackId) && AnswersByTrackId.TryGetValue(trackId, out ResolvedDemoAnswer? match)
            ? match
            : null;
    }

    public static ResolvedDemoAnswer? TryResolveFromMasks(string? titleMask, string? artistMask)
    {
        if (string.IsNullOrWhiteSpace(titleMask) || string.IsNullOrWhiteSpace(artistMask))
        {
            return null;
        }

        string titleShape = MaskShape(titleMask);
        string artistShape = MaskShape(artistMask);

        foreach ((string ts, string ars, ResolvedDemoAnswer answer) in AnswersByMaskShape)
        {
            if (string.Equals(ts, titleShape, StringComparison.Ordinal) &&
                string.Equals(ars, artistShape, StringComparison.Ordinal))
            {
                return answer;
            }
        }

        return null;
    }

    public static string ApplyReveals(string mask, IReadOnlyList<CharRevealDto> reveals, RevealTarget target)
    {
        if (string.IsNullOrEmpty(mask) || reveals.Count == 0)
        {
            return mask;
        }

        char[] chars = mask.ToCharArray();
        foreach (CharRevealDto reveal in reveals)
        {
            if (reveal.Target == target && reveal.Index >= 0 && reveal.Index < chars.Length)
            {
                chars[reveal.Index] = reveal.Char;
            }
        }

        return new string(chars);
    }

    internal static string MaskShape(string input)
    {
        char[] chars = new char[input.Length];
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            chars[i] = char.IsLetterOrDigit(c) || c == '_' ? '_' : c;
        }

        return new string(chars);
    }
}
