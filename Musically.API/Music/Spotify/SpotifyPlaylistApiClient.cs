using System.Net;
using System.Net.Http.Headers;
using Musically.API.Game;
using Musically.API.Persistence.Music.Catalog;

namespace Musically.API.Music.Spotify;

internal sealed class SpotifyPlaylistApiClient(
    IHttpClientFactory httpClientFactory,
    ITrackCatalogService trackCatalog)
{
    public async Task<SpotifyPlaylistsOutcome> FetchPlaylistsWithTokenAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        HttpClient client = httpClientFactory.CreateClient(SpotifyMusicProvider.HttpClientName);
        string? nextUrl = "https://api.spotify.com/v1/me/playlists?limit=50";
        List<SpotifyPlaylistSummary> playlists = [];
        HashSet<string> seenIds = new(StringComparer.Ordinal);

        for (int page = 0; page < SpotifyMusicProvider.MaxPlaylistListPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
        {
            if (!IsValidSpotifyApiPageUri(nextUrl, out Uri? pageUri))
            {
                break;
            }

            using HttpRequestMessage request = new(HttpMethod.Get, pageUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new SpotifyPlaylistsUpstreamError(
                    $"Spotify playlist listing failed with status {(int)response.StatusCode}.");
            }

            SpotifyPlaylistsApiResponse? body = await SpotifyHttpHelpers.ReadJsonAsync<SpotifyPlaylistsApiResponse>(response, cancellationToken);
            if (body?.Items is not null)
            {
                foreach (SpotifyPlaylistApiItem item in body.Items)
                {
                    if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name))
                    {
                        continue;
                    }

                    string playlistId = item.Id.Trim();
                    if (!seenIds.Add(playlistId))
                    {
                        continue;
                    }

                    playlists.Add(new SpotifyPlaylistSummary(
                        playlistId,
                        item.Name.Trim(),
                        Math.Max(0, item.Items?.Total ?? item.Tracks?.Total ?? 0),
                        item.Images?.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Url))?.Url,
                        string.IsNullOrWhiteSpace(item.Owner?.DisplayName) ? null : item.Owner.DisplayName.Trim()));
                }
            }

            nextUrl = body?.Next;
        }

        return new SpotifyPlaylistsSuccess(playlists);
    }

    public async Task<ResolvePlaylistOutcome> FetchAndUpsertPlaylistTracksAsync(
        string normalizedPlaylistId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        HttpClient client = httpClientFactory.CreateClient(SpotifyMusicProvider.HttpClientName);
        string? nextUrl = $"https://api.spotify.com/v1/playlists/{Uri.EscapeDataString(normalizedPlaylistId)}/items?limit=100";
        Dictionary<string, UpsertExternalTrackInput> deduplicated = new(StringComparer.Ordinal);

        for (int page = 0; page < SpotifyMusicProvider.MaxPlaylistTrackPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
        {
            if (!IsValidSpotifyApiPageUri(nextUrl, out Uri? pageUri))
            {
                break;
            }

            using HttpRequestMessage request = new(HttpMethod.Get, pageUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new PlaylistNotFoundOrInvalid(
                    SpotifyMusicProvider.ProviderId,
                    $"Spotify playlist '{normalizedPlaylistId}' was not found.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new PlaylistProviderError(
                    SpotifyMusicProvider.ProviderId,
                    "spotify_playlist_forbidden",
                    $"Spotify returned 403 Forbidden for playlist '{normalizedPlaylistId}'. In Spotify Development Mode, select a playlist you own or collaborate on and ensure your account is allowlisted in the Spotify Developer Dashboard.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new PlaylistProviderError(
                    SpotifyMusicProvider.ProviderId,
                    "spotify_playlist_fetch_failed",
                    $"Spotify playlist request failed with status {(int)response.StatusCode}.");
            }

            SpotifyPlaylistTracksApiResponse? body = await SpotifyHttpHelpers.ReadJsonAsync<SpotifyPlaylistTracksApiResponse>(response, cancellationToken);
            if (body?.Items is not null)
            {
                CollectValidTracks(body.Items, deduplicated);
            }

            nextUrl = body?.Next;
        }

        if (deduplicated.Count == 0)
        {
            return new PlaylistNotFoundOrInvalid(
                SpotifyMusicProvider.ProviderId,
                "Selected Spotify playlist contains no playable tracks.");
        }

        IReadOnlyList<ResolvedMusicTrack> persisted = await trackCatalog.UpsertExternalTracksAsync(
            deduplicated.Values.ToArray(),
            cancellationToken);

        return new PlaylistResolutionSuccess(persisted);
    }

    private static void CollectValidTracks(
        List<SpotifyPlaylistTrackApiItem> items,
        Dictionary<string, UpsertExternalTrackInput> deduplicated)
    {
        foreach (SpotifyPlaylistTrackApiItem entry in items)
        {
            SpotifyTrackApiObject? mediaTrack = entry.Item ?? entry.Track;
            if (entry.IsLocal || mediaTrack is null)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(mediaTrack.Type) &&
                !string.Equals(mediaTrack.Type, "track", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(mediaTrack.Id) || string.IsNullOrWhiteSpace(mediaTrack.Name))
            {
                continue;
            }

            string externalTrackId = string.IsNullOrWhiteSpace(mediaTrack.Uri)
                ? $"spotify:track:{mediaTrack.Id.Trim()}"
                : mediaTrack.Uri.Trim();

            if (deduplicated.ContainsKey(externalTrackId))
            {
                continue;
            }

            string rawTitle = mediaTrack.Name.Trim();
            string sanitized = TitleSanitizer.Sanitize(rawTitle);
            string cleanTitle = string.IsNullOrWhiteSpace(sanitized) ? rawTitle : sanitized;

            string[] artists = mediaTrack.Artists?
                .Select(a => a.Name?.Trim())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Cast<string>()
                .ToArray() ?? [];
            string artistName = artists.Length > 0 ? string.Join(", ", artists) : "Unknown Artist";

            string? albumArtUrl = mediaTrack.Album?.Images?
                .FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Url))?.Url;
            int? releaseYear = ParseReleaseYear(mediaTrack.Album?.ReleaseDate);

            (int startOffsetMs, int durationMs) = SpotifyMusicProvider.ComputeClipWindow(mediaTrack.DurationMs);

            deduplicated[externalTrackId] = new UpsertExternalTrackInput(
                SpotifyMusicProvider.ProviderId,
                externalTrackId,
                rawTitle,
                cleanTitle,
                artistName,
                albumArtUrl,
                startOffsetMs,
                durationMs,
                releaseYear);
        }
    }

    internal static int? ParseReleaseYear(string? releaseDate)
    {
        if (string.IsNullOrWhiteSpace(releaseDate) || releaseDate.Length < 4)
        {
            return null;
        }

        ReadOnlySpan<char> span = releaseDate.AsSpan().Trim();
        if (span.Length < 4 || !int.TryParse(span[..4], out int year))
        {
            return null;
        }

        return year is >= 1900 and <= 2100 ? year : null;
    }

    private static bool IsValidSpotifyApiPageUri(string? nextUrl, out Uri? pageUri)
    {
        if (Uri.TryCreate(nextUrl, UriKind.Absolute, out Uri? parsed) &&
            string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(parsed.Host, "api.spotify.com", StringComparison.OrdinalIgnoreCase))
        {
            pageUri = parsed;
            return true;
        }

        pageUri = null;
        return false;
    }
}
