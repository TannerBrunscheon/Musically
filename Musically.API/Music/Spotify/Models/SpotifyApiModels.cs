using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Musically.API.Music.Spotify;

internal static class SpotifyHttpHelpers
{
    public static readonly Uri AccountsAuthorizeEndpoint = new("https://accounts.spotify.com/authorize");
    public static readonly Uri AccountsTokenEndpoint = new("https://accounts.spotify.com/api/token");
    public static readonly Uri ApiMeEndpoint = new("https://api.spotify.com/v1/me");
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static HttpRequestMessage CreateTokenRequest(
        SpotifyOptions opts,
        Dictionary<string, string> formFields)
    {
        HttpRequestMessage request = new(HttpMethod.Post, AccountsTokenEndpoint)
        {
            Content = new FormUrlEncodedContent(formFields)
        };

        string credentials = $"{opts.ClientId!.Trim()}:{opts.ClientSecret!.Trim()}";
        string encodedCredentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encodedCredentials);
        return request;
    }

    public static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string raw = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(raw, JsonOptions);
    }
}

internal sealed record SpotifyOAuthStatePayload(
    Guid UserId,
    string ReturnUrl,
    string Nonce,
    DateTimeOffset ExpiresAtUtc);

internal sealed class SpotifyTokenApiResponse
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }
}

internal sealed class SpotifyMeApiResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

internal sealed class SpotifyImageApiObject
{
    [JsonPropertyName("url")]
    public string? Url { get; init; }
}

internal sealed class SpotifyPlaylistTracksCountObject
{
    [JsonPropertyName("total")]
    public int Total { get; init; }
}

internal sealed class SpotifyOwnerApiObject
{
    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }
}

internal sealed class SpotifyPlaylistApiItem
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("items")]
    public SpotifyPlaylistTracksCountObject? Items { get; init; }

    [JsonPropertyName("tracks")]
    public SpotifyPlaylistTracksCountObject? Tracks { get; init; }

    [JsonPropertyName("images")]
    public List<SpotifyImageApiObject>? Images { get; init; }

    [JsonPropertyName("owner")]
    public SpotifyOwnerApiObject? Owner { get; init; }
}

internal sealed class SpotifyPlaylistsApiResponse
{
    [JsonPropertyName("items")]
    public List<SpotifyPlaylistApiItem>? Items { get; init; }

    [JsonPropertyName("next")]
    public string? Next { get; init; }
}

internal sealed class SpotifyArtistApiObject
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

internal sealed class SpotifyAlbumApiObject
{
    [JsonPropertyName("images")]
    public List<SpotifyImageApiObject>? Images { get; init; }

    [JsonPropertyName("release_date")]
    public string? ReleaseDate { get; init; }
}

internal sealed class SpotifyTrackApiObject
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("uri")]
    public string? Uri { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("duration_ms")]
    public int DurationMs { get; init; }

    [JsonPropertyName("artists")]
    public List<SpotifyArtistApiObject>? Artists { get; init; }

    [JsonPropertyName("album")]
    public SpotifyAlbumApiObject? Album { get; init; }
}

internal sealed class SpotifyPlaylistTrackApiItem
{
    [JsonPropertyName("is_local")]
    public bool IsLocal { get; init; }

    [JsonPropertyName("item")]
    public SpotifyTrackApiObject? Item { get; init; }

    [JsonPropertyName("track")]
    public SpotifyTrackApiObject? Track { get; init; }
}

internal sealed class SpotifyPlaylistTracksApiResponse
{
    [JsonPropertyName("items")]
    public List<SpotifyPlaylistTrackApiItem>? Items { get; init; }

    [JsonPropertyName("next")]
    public string? Next { get; init; }
}
