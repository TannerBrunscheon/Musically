using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.API.Music;

/// <summary>
/// Spotify Premium Host playback and playlist integration (<c>"spotify"</c>) using Data Protection
/// encrypted refresh tokens in <c>user_music_connections</c> and injectable <see cref="HttpClient"/>.
/// </summary>
public sealed class SpotifyMusicProvider : IMusicProvider
{
    public const string ProviderId = "spotify";
    public const string HttpClientName = nameof(SpotifyMusicProvider);
    public const string RefreshTokenProtectorPurpose = "Musically.MusicConnection.RefreshToken.v1";
    public const string OAuthStateProtectorPurpose = "Musically.MusicConnection.SpotifyOAuthState.v1";
    public const int MaxPlaylistListPages = 20;
    public const int MaxPlaylistTrackPages = 20;

    private static readonly Uri AccountsAuthorizeEndpoint = new("https://accounts.spotify.com/authorize");
    private static readonly Uri AccountsTokenEndpoint = new("https://accounts.spotify.com/api/token");
    private static readonly Uri ApiMeEndpoint = new("https://api.spotify.com/v1/me");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record SpotifyOAuthStatePayload(
        Guid UserId,
        string ReturnUrl,
        string Nonce,
        DateTimeOffset ExpiresAtUtc);

    private sealed class SpotifyTokenApiResponse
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

    private sealed class SpotifyMeApiResponse
    {
        [JsonPropertyName("id")]
        public string? Id { get; init; }
    }

    private sealed class SpotifyImageApiObject
    {
        [JsonPropertyName("url")]
        public string? Url { get; init; }
    }

    private sealed class SpotifyPlaylistTracksCountObject
    {
        [JsonPropertyName("total")]
        public int Total { get; init; }
    }

    private sealed class SpotifyOwnerApiObject
    {
        [JsonPropertyName("display_name")]
        public string? DisplayName { get; init; }
    }

    private sealed class SpotifyPlaylistApiItem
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

    private sealed class SpotifyPlaylistsApiResponse
    {
        [JsonPropertyName("items")]
        public List<SpotifyPlaylistApiItem>? Items { get; init; }

        [JsonPropertyName("next")]
        public string? Next { get; init; }
    }

    private sealed class SpotifyArtistApiObject
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed class SpotifyAlbumApiObject
    {
        [JsonPropertyName("images")]
        public List<SpotifyImageApiObject>? Images { get; init; }
    }

    private sealed class SpotifyTrackApiObject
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

    private sealed class SpotifyPlaylistTrackApiItem
    {
        [JsonPropertyName("is_local")]
        public bool IsLocal { get; init; }

        [JsonPropertyName("item")]
        public SpotifyTrackApiObject? Item { get; init; }

        [JsonPropertyName("track")]
        public SpotifyTrackApiObject? Track { get; init; }
    }

    private sealed class SpotifyPlaylistTracksApiResponse
    {
        [JsonPropertyName("items")]
        public List<SpotifyPlaylistTrackApiItem>? Items { get; init; }

        [JsonPropertyName("next")]
        public string? Next { get; init; }
    }

    private sealed class SingleHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            _ = name;
            return httpClient;
        }
    }

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<SpotifyOptions> _options;
    private readonly IMusicConnectionStore _connectionStore;
    private readonly ITrackCatalogService _trackCatalog;
    private readonly IDataProtector _refreshTokenProtector;
    private readonly IDataProtector _oauthStateProtector;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public SpotifyMusicProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<SpotifyOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        IMusicConnectionStore connectionStore,
        ITrackCatalogService trackCatalog,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(connectionStore);
        ArgumentNullException.ThrowIfNull(trackCatalog);

        _httpClientFactory = httpClientFactory;
        _options = options;
        _connectionStore = connectionStore;
        _trackCatalog = trackCatalog;
        _refreshTokenProtector = dataProtectionProvider.CreateProtector(RefreshTokenProtectorPurpose);
        _oauthStateProtector = dataProtectionProvider.CreateProtector(OAuthStateProtectorPurpose);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static SpotifyMusicProvider CreateWithHttpClient(
        HttpClient httpClient,
        IOptions<SpotifyOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        IMusicConnectionStore connectionStore,
        ITrackCatalogService trackCatalog,
        TimeProvider? timeProvider = null) =>
        new(
            new SingleHttpClientFactory(httpClient ?? throw new ArgumentNullException(nameof(httpClient))),
            options,
            dataProtectionProvider,
            connectionStore,
            trackCatalog,
            timeProvider);

    public string ProviderType => ProviderId;
    public string DisplayName => "Spotify Premium";
    public bool RequiresUserConnection => true;
    public bool IsConfigured => _options.Value.IsConfigured;

    public async Task<bool> IsConnectedAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        UserMusicConnectionRecord? record = await _connectionStore.GetConnectionAsync(userId, ProviderType, cancellationToken);
        return record is not null;
    }

    public SpotifyConnectOutcome BeginConnect(Guid userId, string? returnUrl, string callbackUri)
    {
        string targetReturnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/host" : returnUrl.Trim();
        if (!SecurityGuards.IsLocalReturnUrl(targetReturnUrl))
        {
            return new SpotifyConnectInvalidReturnUrl("returnUrl must be a local root-relative path.");
        }

        SpotifyOptions opts = _options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyConnectNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        SpotifyOAuthStatePayload payload = new(
            userId,
            targetReturnUrl,
            nonce,
            _timeProvider.GetUtcNow().AddMinutes(10));

        string protectedState = _oauthStateProtector.Protect(JsonSerializer.Serialize(payload, JsonOptions));

        string authorizeUrl =
            $"{AccountsAuthorizeEndpoint.AbsoluteUri}" +
            $"?client_id={Uri.EscapeDataString(opts.ClientId!.Trim())}" +
            "&response_type=code" +
            $"&redirect_uri={Uri.EscapeDataString(callbackUri)}" +
            $"&scope={Uri.EscapeDataString(opts.EffectiveScopes)}" +
            $"&state={Uri.EscapeDataString(protectedState)}";

        return new SpotifyConnectRedirect(authorizeUrl, nonce);
    }

    public Task<SpotifyCallbackOutcome> CompleteCallbackAsync(
        Guid currentUserId,
        string? code,
        string? state,
        string? error,
        string callbackUri,
        CancellationToken cancellationToken = default) =>
        CompleteCallbackAsync(
            currentUserId,
            code,
            state,
            error,
            callbackUri,
            expectedNonce: null,
            cancellationToken);

    public async Task<SpotifyCallbackOutcome> CompleteCallbackAsync(
        Guid currentUserId,
        string? code,
        string? state,
        string? error,
        string callbackUri,
        string? expectedNonce,
        CancellationToken cancellationToken = default)
    {
        SpotifyOptions opts = _options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyCallbackNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        if (string.IsNullOrWhiteSpace(state))
        {
            return new SpotifyCallbackInvalidState("Missing OAuth state parameter.");
        }

        SpotifyOAuthStatePayload? payload;
        try
        {
            string json = _oauthStateProtector.Unprotect(state);
            payload = JsonSerializer.Deserialize<SpotifyOAuthStatePayload>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return new SpotifyCallbackInvalidState("OAuth state signature is invalid.");
        }

        if (payload is null ||
            payload.UserId != currentUserId ||
            payload.ExpiresAtUtc <= _timeProvider.GetUtcNow() ||
            !SecurityGuards.IsLocalReturnUrl(payload.ReturnUrl))
        {
            return new SpotifyCallbackInvalidState("OAuth state is expired or does not match the signed-in user.");
        }

        if (string.IsNullOrWhiteSpace(expectedNonce) ||
            string.IsNullOrWhiteSpace(payload.Nonce) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(payload.Nonce),
                Encoding.UTF8.GetBytes(expectedNonce.Trim())))
        {
            return new SpotifyCallbackInvalidState("OAuth state correlation cookie is missing or invalid.");
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            return new SpotifyCallbackDenied(payload.ReturnUrl, error.Trim());
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return new SpotifyCallbackInvalidState("Spotify authorization code is missing.");
        }

        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);

        using HttpRequestMessage tokenRequest = CreateTokenRequest(
            opts,
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code.Trim(),
                ["redirect_uri"] = callbackUri
            });

        using HttpResponseMessage tokenResponse = await client.SendAsync(tokenRequest, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode)
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "token_exchange_failed");
        }

        SpotifyTokenApiResponse? tokenBody = await ReadJsonAsync<SpotifyTokenApiResponse>(tokenResponse, cancellationToken);
        if (tokenBody is null ||
            string.IsNullOrWhiteSpace(tokenBody.AccessToken) ||
            string.IsNullOrWhiteSpace(tokenBody.RefreshToken))
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "token_response_invalid");
        }

        using HttpRequestMessage meRequest = new(HttpMethod.Get, ApiMeEndpoint);
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenBody.AccessToken);

        using HttpResponseMessage meResponse = await client.SendAsync(meRequest, cancellationToken);
        if (!meResponse.IsSuccessStatusCode)
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "profile_lookup_failed");
        }

        SpotifyMeApiResponse? meBody = await ReadJsonAsync<SpotifyMeApiResponse>(meResponse, cancellationToken);
        if (meBody is null || string.IsNullOrWhiteSpace(meBody.Id))
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "profile_response_invalid");
        }

        string encryptedRefreshToken = _refreshTokenProtector.Protect(tokenBody.RefreshToken.Trim());
        string grantedScopes = string.IsNullOrWhiteSpace(tokenBody.Scope)
            ? opts.EffectiveScopes
            : tokenBody.Scope.Trim();

        await _connectionStore.UpsertConnectionAsync(
            currentUserId,
            ProviderType,
            meBody.Id.Trim(),
            encryptedRefreshToken,
            grantedScopes,
            cancellationToken);

        return new SpotifyCallbackSuccess(payload.ReturnUrl);
    }

    public Task<bool> DisconnectAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _connectionStore.DeleteConnectionAsync(userId, ProviderType, cancellationToken);

    public async Task<SpotifyTokenOutcome> GetAccessTokenAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        SpotifyOptions opts = _options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyTokenNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        UserMusicConnectionRecord? existing = await _connectionStore.GetConnectionAsync(userId, ProviderType, cancellationToken);
        if (existing is null)
        {
            return new SpotifyTokenNotConnected("No Spotify account is connected for the current user.");
        }

        string refreshToken;
        try
        {
            refreshToken = _refreshTokenProtector.Unprotect(existing.EncryptedRefreshToken);
        }
        catch (CryptographicException)
        {
            return new SpotifyTokenRefreshFailed("Stored Spotify credentials could not be decrypted. Please reconnect Spotify.");
        }

        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
        using HttpRequestMessage refreshRequest = CreateTokenRequest(
            opts,
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken
            });

        using HttpResponseMessage refreshResponse = await client.SendAsync(refreshRequest, cancellationToken);
        if (!refreshResponse.IsSuccessStatusCode)
        {
            return new SpotifyTokenRefreshFailed($"Spotify token refresh failed with status {(int)refreshResponse.StatusCode}.");
        }

        SpotifyTokenApiResponse? tokenBody = await ReadJsonAsync<SpotifyTokenApiResponse>(refreshResponse, cancellationToken);
        if (tokenBody is null || string.IsNullOrWhiteSpace(tokenBody.AccessToken))
        {
            return new SpotifyTokenRefreshFailed("Spotify token refresh returned an empty access token.");
        }

        if (!string.IsNullOrWhiteSpace(tokenBody.RefreshToken))
        {
            string rotatedEncrypted = _refreshTokenProtector.Protect(tokenBody.RefreshToken.Trim());
            string nextScopes = string.IsNullOrWhiteSpace(tokenBody.Scope)
                ? existing.Scopes
                : tokenBody.Scope.Trim();

            await _connectionStore.UpsertConnectionAsync(
                userId,
                ProviderType,
                existing.ExternalAccountId,
                rotatedEncrypted,
                nextScopes,
                cancellationToken);
        }

        int expiresInSeconds = tokenBody.ExpiresIn > 0 ? tokenBody.ExpiresIn : 3600;
        DateTimeOffset expiresAtUtc = _timeProvider.GetUtcNow().AddSeconds(expiresInSeconds);
        return new SpotifyTokenSuccess(tokenBody.AccessToken.Trim(), expiresAtUtc);
    }

    public async Task<SpotifyPlaylistsOutcome> GetPlaylistsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await GetAccessTokenAsync(userId, cancellationToken) switch
        {
            SpotifyTokenNotConfigured notConfigured => new SpotifyPlaylistsNotConfigured(notConfigured.Message),
            SpotifyTokenNotConnected notConnected => new SpotifyPlaylistsNotConnected(notConnected.Message),
            SpotifyTokenRefreshFailed refreshFailed => new SpotifyPlaylistsUpstreamError(refreshFailed.Message),
            SpotifyTokenSuccess tokenSuccess => await FetchPlaylistsWithTokenAsync(tokenSuccess.AccessToken, cancellationToken)
        };

    private async Task<SpotifyPlaylistsOutcome> FetchPlaylistsWithTokenAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
        string? nextUrl = "https://api.spotify.com/v1/me/playlists?limit=50";
        List<SpotifyPlaylistSummary> playlists = [];
        HashSet<string> seenIds = new(StringComparer.Ordinal);

        for (int page = 0; page < MaxPlaylistListPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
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

            SpotifyPlaylistsApiResponse? body = await ReadJsonAsync<SpotifyPlaylistsApiResponse>(response, cancellationToken);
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

    public async Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
        Guid hostUserId,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return new PlaylistProviderNotConfigured(
                ProviderType,
                "Spotify integration is not configured on this server.");
        }

        if (!TryNormalizePlaylistId(externalPlaylistId, out string normalizedPlaylistId))
        {
            return new PlaylistNotFoundOrInvalid(
                ProviderType,
                "A valid Spotify playlist ID is required.");
        }

        return await GetAccessTokenAsync(hostUserId, cancellationToken) switch
        {
            SpotifyTokenNotConfigured notConfigured => new PlaylistProviderNotConfigured(ProviderType, notConfigured.Message),
            SpotifyTokenNotConnected notConnected => new PlaylistUserConnectionRequired(ProviderType, notConnected.Message),
            SpotifyTokenRefreshFailed refreshFailed => new PlaylistProviderError(ProviderType, "spotify_token_refresh_failed", refreshFailed.Message),
            SpotifyTokenSuccess tokenSuccess => await FetchAndUpsertPlaylistTracksAsync(normalizedPlaylistId, tokenSuccess.AccessToken, cancellationToken)
        };
    }

    private async Task<ResolvePlaylistOutcome> FetchAndUpsertPlaylistTracksAsync(
        string normalizedPlaylistId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
        string? nextUrl = $"https://api.spotify.com/v1/playlists/{Uri.EscapeDataString(normalizedPlaylistId)}/items?limit=100";
        Dictionary<string, UpsertExternalTrackInput> deduplicated = new(StringComparer.Ordinal);

        for (int page = 0; page < MaxPlaylistTrackPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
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
                    ProviderType,
                    $"Spotify playlist '{normalizedPlaylistId}' was not found.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new PlaylistProviderError(
                    ProviderType,
                    "spotify_playlist_forbidden",
                    $"Spotify returned 403 Forbidden for playlist '{normalizedPlaylistId}'. In Spotify Development Mode, select a playlist you own or collaborate on and ensure your account is allowlisted in the Spotify Developer Dashboard.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new PlaylistProviderError(
                    ProviderType,
                    "spotify_playlist_fetch_failed",
                    $"Spotify playlist request failed with status {(int)response.StatusCode}.");
            }

            SpotifyPlaylistTracksApiResponse? body = await ReadJsonAsync<SpotifyPlaylistTracksApiResponse>(response, cancellationToken);
            if (body?.Items is not null)
            {
                foreach (SpotifyPlaylistTrackApiItem entry in body.Items)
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

                    (int startOffsetMs, int durationMs) = ComputeClipWindow(mediaTrack.DurationMs);

                    deduplicated[externalTrackId] = new UpsertExternalTrackInput(
                        ProviderType,
                        externalTrackId,
                        rawTitle,
                        cleanTitle,
                        artistName,
                        albumArtUrl,
                        startOffsetMs,
                        durationMs);
                }
            }

            nextUrl = body?.Next;
        }

        if (deduplicated.Count == 0)
        {
            return new PlaylistNotFoundOrInvalid(
                ProviderType,
                "Selected Spotify playlist contains no playable tracks.");
        }

        IReadOnlyList<ResolvedMusicTrack> persisted = await _trackCatalog.UpsertExternalTracksAsync(
            deduplicated.Values.ToArray(),
            cancellationToken);

        return new PlaylistResolutionSuccess(persisted);
    }

    public Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
        SelectedTrack track,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(track);

        if (!IsConfigured)
        {
            return Task.FromResult<ResolvePlaybackOutcome>(
                new PlaybackUnavailable(ProviderType, "Spotify integration is not configured on this server."));
        }

        if (string.IsNullOrWhiteSpace(track.PlaybackUri))
        {
            return Task.FromResult<ResolvePlaybackOutcome>(
                new PlaybackUnavailable(ProviderType, "Track is missing a Spotify URI."));
        }

        string trimmedUri = track.PlaybackUri.Trim();
        string spotifyUri = trimmedUri.StartsWith("spotify:track:", StringComparison.OrdinalIgnoreCase)
            ? trimmedUri
            : $"spotify:track:{trimmedUri}";

        return Task.FromResult<ResolvePlaybackOutcome>(
            new PlaybackResolutionSuccess(
                new ResolvedPlayback(
                    ProviderType,
                    spotifyUri,
                    Math.Max(0, track.StartOffsetMs),
                    Math.Max(1000, track.DurationMs))));
    }

    /// <summary>
    /// Computes a safe non-negative clip window (<c>startOffsetMs</c>, <c>durationMs</c>) within the source track length.
    /// </summary>
    public static (int StartOffsetMs, int DurationMs) ComputeClipWindow(
        int trackDurationMs,
        int defaultClipDurationMs = 60000)
    {
        int targetClipMs = Math.Max(1000, defaultClipDurationMs);
        if (trackDurationMs <= 0)
        {
            return (0, targetClipMs);
        }

        // Always start playback at the beginning of the song (0 ms) for up to one minute.
        return (0, Math.Min(targetClipMs, Math.Max(1000, trackDurationMs)));
    }

    public static bool TryNormalizePlaylistId(string? rawPlaylistId, out string normalizedPlaylistId)
    {
        normalizedPlaylistId = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPlaylistId))
        {
            return false;
        }

        string candidate = rawPlaylistId.Trim();
        const string uriPrefix = "spotify:playlist:";
        if (candidate.StartsWith(uriPrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[uriPrefix.Length..];
        }

        if (candidate.Length is < 1 or > 128)
        {
            return false;
        }

        foreach (char c in candidate)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
            {
                return false;
            }
        }

        normalizedPlaylistId = candidate;
        return true;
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

    private static HttpRequestMessage CreateTokenRequest(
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

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string raw = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(raw, JsonOptions);
    }
}
