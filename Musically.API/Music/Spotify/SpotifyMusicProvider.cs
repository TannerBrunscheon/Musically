using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Music.Spotify;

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

    private sealed class SingleHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            _ = name;
            return httpClient;
        }
    }

    private readonly IOptions<SpotifyOptions> _options;
    private readonly IMusicConnectionStore _connectionStore;
    private readonly SpotifyOAuthClient _oauthClient;
    private readonly SpotifyPlaylistApiClient _playlistClient;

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

        _options = options;
        _connectionStore = connectionStore;
        TimeProvider effectiveClock = timeProvider ?? TimeProvider.System;
        _oauthClient = new SpotifyOAuthClient(httpClientFactory, options, dataProtectionProvider, connectionStore, effectiveClock);
        _playlistClient = new SpotifyPlaylistApiClient(httpClientFactory, trackCatalog);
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

    public SpotifyConnectOutcome BeginConnect(Guid userId, string? returnUrl, string callbackUri) =>
        _oauthClient.BeginConnect(userId, returnUrl, callbackUri);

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

    public Task<SpotifyCallbackOutcome> CompleteCallbackAsync(
        Guid currentUserId,
        string? code,
        string? state,
        string? error,
        string callbackUri,
        string? expectedNonce,
        CancellationToken cancellationToken = default) =>
        _oauthClient.CompleteCallbackAsync(currentUserId, code, state, error, callbackUri, expectedNonce, cancellationToken);

    public Task<bool> DisconnectAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _connectionStore.DeleteConnectionAsync(userId, ProviderType, cancellationToken);

    public Task<SpotifyTokenOutcome> GetAccessTokenAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _oauthClient.GetAccessTokenAsync(userId, cancellationToken);

    public async Task<SpotifyPlaylistsOutcome> GetPlaylistsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _oauthClient.GetAccessTokenAsync(userId, cancellationToken) switch
        {
            SpotifyTokenNotConfigured notConfigured => new SpotifyPlaylistsNotConfigured(notConfigured.Message),
            SpotifyTokenNotConnected notConnected => new SpotifyPlaylistsNotConnected(notConnected.Message),
            SpotifyTokenRefreshFailed refreshFailed => new SpotifyPlaylistsUpstreamError(refreshFailed.Message),
            SpotifyTokenSuccess tokenSuccess => await _playlistClient.FetchPlaylistsWithTokenAsync(tokenSuccess.AccessToken, cancellationToken)
        };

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

        return await _oauthClient.GetAccessTokenAsync(hostUserId, cancellationToken) switch
        {
            SpotifyTokenNotConfigured notConfigured => new PlaylistProviderNotConfigured(ProviderType, notConfigured.Message),
            SpotifyTokenNotConnected notConnected => new PlaylistUserConnectionRequired(ProviderType, notConnected.Message),
            SpotifyTokenRefreshFailed refreshFailed => new PlaylistProviderError(ProviderType, "spotify_token_refresh_failed", refreshFailed.Message),
            SpotifyTokenSuccess tokenSuccess => await _playlistClient.FetchAndUpsertPlaylistTracksAsync(normalizedPlaylistId, tokenSuccess.AccessToken, cancellationToken)
        };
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
}
