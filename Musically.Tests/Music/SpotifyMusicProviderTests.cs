using Musically.API.Game;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Musically.API.Music;
using Musically.API.Music.Spotify;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.InMemory;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Persistence.Music.Connections.InMemory;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Music;

public sealed class SpotifyMusicProviderTests
{
    [Fact]
    public void SpotifyOptions_ResolveCallbackUri_EnforcesLoopback127001InDevelopment()
    {
        SpotifyOptions options = new();

        string devLocalhost = options.ResolveCallbackUri("http", new HostString("localhost", 8080), isDevelopment: true);
        Assert.Equal("http://127.0.0.1:8080/api/music/spotify/callback", devLocalhost);

        string devLoopback = options.ResolveCallbackUri("http", new HostString("127.0.0.1", 5200), isDevelopment: true);
        Assert.Equal("http://127.0.0.1:5200/api/music/spotify/callback", devLoopback);

        string prodUrl = options.ResolveCallbackUri("https", new HostString("musically.northforty.dev"), isDevelopment: false);
        Assert.Equal("https://musically.northforty.dev/api/music/spotify/callback", prodUrl);

        SpotifyOptions configuredLocal = new()
        {
            RedirectUri = "http://localhost:8080/api/music/spotify/callback"
        };
        Assert.Equal(
            "http://127.0.0.1:8080/api/music/spotify/callback",
            configuredLocal.ResolveCallbackUri("http", new HostString("ignored", 80), isDevelopment: true));
    }

    [Fact]
    public void SpotifyMusicProvider_ComputeClipWindow_ProducesSafeNonNegativeOffsets()
    {
        Assert.Equal((0, 60000), SpotifyMusicProvider.ComputeClipWindow(0));
        Assert.Equal((0, 22000), SpotifyMusicProvider.ComputeClipWindow(22000));
        Assert.Equal((0, 60000), SpotifyMusicProvider.ComputeClipWindow(60000));
        Assert.Equal((0, 40000), SpotifyMusicProvider.ComputeClipWindow(40000));
        Assert.Equal((0, 60000), SpotifyMusicProvider.ComputeClipWindow(180000));
    }

    [Fact]
    public async Task SpotifyMusicProvider_Unit_ValidatesStateEncryptsTokensAndSanitizesPlaylistTitles()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeSpotifyHttpHandler handler = new();
        using HttpClient httpClient = new(handler);
        IDataProtectionProvider dp = DataProtectionProvider.Create("MusicallyUnitTest");
        InMemoryMusicConnectionStore connectionStore = new();
        InMemoryTrackCatalogService catalogService = new(new InMemoryRoomDatabase([]));
        IOptions<SpotifyOptions> options = Options.Create(new SpotifyOptions
        {
            ClientId = "cid",
            ClientSecret = "csecret"
        });

        SpotifyMusicProvider provider = SpotifyMusicProvider.CreateWithHttpClient(
            httpClient,
            options,
            dp,
            connectionStore,
            catalogService,
            time);
        Guid userId = Guid.NewGuid();
        Guid otherUserId = Guid.NewGuid();
        const string callbackUri = "http://127.0.0.1:8080/api/music/spotify/callback";

        // 1. Invalid returnUrl rejected
        SpotifyConnectOutcome badConnect = provider.BeginConnect(userId, "https://evil.com", callbackUri);
        Assert.True(badConnect is SpotifyConnectInvalidReturnUrl);

        // 2. Valid connect builds Spotify authorize URL with protected state
        SpotifyConnectOutcome goodConnect = provider.BeginConnect(userId, "/host?tab=setup", callbackUri);
        SpotifyConnectRedirect redirect = Assert.IsType<SpotifyConnectRedirect>(goodConnect.Value);
        Uri authUri = new(redirect.AuthorizationUrl);
        string? rawState = QueryHelpers.ParseQuery(authUri.Query)["state"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(rawState));

        // 3. Mismatched user state rejected (CSRF protection)
        SpotifyCallbackOutcome wrongUserOutcome = await provider.CompleteCallbackAsync(
            otherUserId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            redirect.Nonce);
        Assert.True(wrongUserOutcome is SpotifyCallbackInvalidState);

        // 4. Missing or mismatched correlation nonce rejected
        SpotifyCallbackOutcome missingNonceOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            expectedNonce: null);
        Assert.True(missingNonceOutcome is SpotifyCallbackInvalidState);

        SpotifyCallbackOutcome wrongNonceOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            expectedNonce: "wrong-nonce");
        Assert.True(wrongNonceOutcome is SpotifyCallbackInvalidState);

        // 5. Expired state rejected
        time.Advance(TimeSpan.FromMinutes(11));
        SpotifyCallbackOutcome expiredOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            redirect.Nonce);
        Assert.True(expiredOutcome is SpotifyCallbackInvalidState);

        // 6. Fresh state + matching nonce succeeds, encrypts refresh token, and allows token refresh + rotation
        SpotifyConnectRedirect freshRedirect = Assert.IsType<SpotifyConnectRedirect>(
            provider.BeginConnect(userId, "/host", callbackUri).Value);
        string freshState = QueryHelpers.ParseQuery(new Uri(freshRedirect.AuthorizationUrl).Query)["state"].ToString();
        SpotifyCallbackOutcome successOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-2",
            freshState,
            error: null,
            callbackUri,
            freshRedirect.Nonce);
        SpotifyCallbackSuccess callbackSuccess = Assert.IsType<SpotifyCallbackSuccess>(successOutcome.Value);
        Assert.Equal("/host", callbackSuccess.ReturnUrl);

        UserMusicConnectionRecord? stored = await connectionStore.GetConnectionAsync(userId, "spotify");
        Assert.NotNull(stored);
        Assert.Equal("spotify-user-42", stored.ExternalAccountId);
        Assert.NotEqual("sp-refresh-initial", stored.EncryptedRefreshToken);

        IDataProtector refreshProtector = dp.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose);
        Assert.Equal("sp-refresh-initial", refreshProtector.Unprotect(stored.EncryptedRefreshToken));

        handler.NextAccessToken = "sp-access-rotated";
        handler.NextRotatedRefreshToken = "sp-refresh-rotated";
        SpotifyTokenOutcome refreshed = await provider.GetAccessTokenAsync(userId);
        SpotifyTokenSuccess tokenSuccess = Assert.IsType<SpotifyTokenSuccess>(refreshed.Value);
        Assert.Equal("sp-access-rotated", tokenSuccess.AccessToken);

        UserMusicConnectionRecord? rotatedConn = await connectionStore.GetConnectionAsync(userId, "spotify");
        Assert.NotNull(rotatedConn);
        Assert.Equal("sp-refresh-rotated", refreshProtector.Unprotect(rotatedConn.EncryptedRefreshToken));

        // 7. Playlist resolution sanitizes titles via TitleSanitizer, skips local items, and sets audio_url = null
        ResolvePlaylistOutcome resolved = await provider.ResolvePlaylistTracksAsync(userId, "spotify:playlist:pl_trivia_90s");
        PlaylistResolutionSuccess playlistSuccess = Assert.IsType<PlaylistResolutionSuccess>(resolved.Value);
        Assert.Equal(2, playlistSuccess.Tracks.Count);

        ResolvedMusicTrack oliver = playlistSuccess.Tracks.Single(t => t.ExternalTrackId == "spotify:track:track001");
        Assert.Equal("Oliver's Army (2020 Remaster)", oliver.RawTitle);
        Assert.Equal("Oliver's Army", oliver.CleanTitle);
        Assert.Null(oliver.AudioUrl);
        Assert.Equal("spotify:track:track001", oliver.PlaybackUri);
        Assert.Equal(0, oliver.StartOffsetMs);
        Assert.Equal(60000, oliver.DurationMs);

        ResolvedMusicTrack midnight = playlistSuccess.Tracks.Single(t => t.ExternalTrackId == "spotify:track:track002");
        Assert.Equal("Midnight Skyline", midnight.CleanTitle);
        Assert.Equal(0, midnight.StartOffsetMs);
        Assert.Equal(24000, midnight.DurationMs);

        ResolvePlaylistOutcome forbiddenOutcome = await provider.ResolvePlaylistTracksAsync(userId, "forbidden_pl");
        PlaylistProviderError forbiddenError = Assert.IsType<PlaylistProviderError>(forbiddenOutcome.Value);
        Assert.Equal("spotify_playlist_forbidden", forbiddenError.ErrorCode);
        Assert.Contains("own or collaborate on", forbiddenError.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SpotifyMusicProvider_GetPlaylistsAsync_PaginatesBeyond50DeduplicatesAndStopsOnUntrustedNextUrl()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        IDataProtectionProvider dp = DataProtectionProvider.Create("MusicallySpotifyPaginationTest");
        InMemoryMusicConnectionStore connectionStore = new();
        InMemoryTrackCatalogService catalogService = new(new InMemoryRoomDatabase([]));
        IOptions<SpotifyOptions> options = Options.Create(new SpotifyOptions
        {
            ClientId = "cid",
            ClientSecret = "csecret"
        });

        Guid userId = Guid.NewGuid();
        string encryptedRefresh = dp.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose).Protect("refresh-1");
        await connectionStore.UpsertConnectionAsync(userId, SpotifyMusicProvider.ProviderId, "sp-user", encryptedRefresh, "playlist-read-private");

        int requestedPages = 0;
        using HttpClient httpClient = new(new DelegateHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://accounts.spotify.com/api/token")
            {
                return MusicProviderTestFactory.JsonOk(new { access_token = "tok-1", expires_in = 3600 });
            }

            if (req.RequestUri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/me/playlists", StringComparison.Ordinal))
            {
                requestedPages++;
                if (requestedPages == 1)
                {
                    object[] items = Enumerable.Range(1, 50)
                        .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                        .ToArray();
                    return MusicProviderTestFactory.JsonOk(new { items, next = "https://api.spotify.com/v1/me/playlists?offset=50&limit=50" });
                }

                if (requestedPages == 2)
                {
                    object[] items = Enumerable.Range(50, 50)
                        .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                        .ToArray();
                    return MusicProviderTestFactory.JsonOk(new { items, next = "https://api.spotify.com/v1/me/playlists?offset=100&limit=50" });
                }

                object[] finalItems = Enumerable.Range(100, 5)
                    .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                    .ToArray();
                return MusicProviderTestFactory.JsonOk(new { items = finalItems, next = "https://evil.example/v1/me/playlists?offset=150" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        SpotifyMusicProvider provider = SpotifyMusicProvider.CreateWithHttpClient(
            httpClient, options, dp, connectionStore, catalogService, time);

        SpotifyPlaylistsOutcome outcome = await provider.GetPlaylistsAsync(userId);
        SpotifyPlaylistsSuccess success = Assert.IsType<SpotifyPlaylistsSuccess>(outcome.Value);
        Assert.Equal(3, requestedPages);
        Assert.Equal(104, success.Playlists.Count);
        Assert.Contains(success.Playlists, p => p.Id == "pl-1");
        Assert.Contains(success.Playlists, p => p.Id == "pl-104");
    }

    [Fact]
    public async Task SpotifyMusicProvider_ResolvePlaylistTracksAsync_PaginatesBeyondFivePages()
    {
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        IDataProtectionProvider dp = DataProtectionProvider.Create("MusicallySpotifyTrackPagesTest");
        InMemoryMusicConnectionStore connectionStore = new();
        InMemoryTrackCatalogService catalogService = new(new InMemoryRoomDatabase([]));
        IOptions<SpotifyOptions> options = Options.Create(new SpotifyOptions
        {
            ClientId = "cid",
            ClientSecret = "csecret"
        });

        Guid userId = Guid.NewGuid();
        string encryptedRefresh = dp.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose).Protect("refresh-2");
        await connectionStore.UpsertConnectionAsync(userId, SpotifyMusicProvider.ProviderId, "sp-user", encryptedRefresh, "playlist-read-private");

        const int totalPages = 7;
        int requestedPages = 0;
        using HttpClient httpClient = new(new DelegateHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://accounts.spotify.com/api/token")
            {
                return MusicProviderTestFactory.JsonOk(new { access_token = "tok-2", expires_in = 3600 });
            }

            if (req.RequestUri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/playlists/bigplaylist/items", StringComparison.Ordinal))
            {
                requestedPages++;
                int baseNum = (requestedPages - 1) * 2;
                object[] items =
                [
                    new
                    {
                        is_local = false,
                        track = new
                        {
                            id = $"trk-{baseNum + 1}",
                            uri = $"spotify:track:trk-{baseNum + 1}",
                            name = $"Song {baseNum + 1}",
                            type = "track",
                            duration_ms = 180000,
                            artists = new[] { new { name = $"Artist {baseNum + 1}" } }
                        }
                    },
                    new
                    {
                        is_local = false,
                        track = new
                        {
                            id = $"trk-{baseNum + 2}",
                            uri = $"spotify:track:trk-{baseNum + 2}",
                            name = $"Song {baseNum + 2}",
                            type = "track",
                            duration_ms = 180000,
                            artists = new[] { new { name = $"Artist {baseNum + 2}" } }
                        }
                    }
                ];

                string? next = requestedPages < totalPages
                    ? $"https://api.spotify.com/v1/playlists/bigplaylist/items?offset={requestedPages * 100}&limit=100"
                    : null;
                return MusicProviderTestFactory.JsonOk(new { items, next });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        SpotifyMusicProvider provider = SpotifyMusicProvider.CreateWithHttpClient(
            httpClient, options, dp, connectionStore, catalogService, time);

        ResolvePlaylistOutcome outcome = await provider.ResolvePlaylistTracksAsync(userId, "bigplaylist");
        PlaylistResolutionSuccess success = Assert.IsType<PlaylistResolutionSuccess>(outcome.Value);
        Assert.Equal(totalPages, requestedPages);
        Assert.Equal(totalPages * 2, success.Tracks.Count);
    }

    [Fact]
    public async Task SpotifyMusicProvider_TryNormalizePlaylistId_And_ResolvePlaybackAsync_EnforceValidationRules()
    {
        Assert.True(SpotifyMusicProvider.TryNormalizePlaylistId("spotify:playlist:pl_valid-123", out string normalized));
        Assert.Equal("pl_valid-123", normalized);
        Assert.False(SpotifyMusicProvider.TryNormalizePlaylistId("bad/playlist?id", out _));
        Assert.False(SpotifyMusicProvider.TryNormalizePlaylistId("   ", out _));

        IDataProtectionProvider dp = DataProtectionProvider.Create("MusicallyPlaybackResolveTest");
        using HttpClient client = new(new DelegateHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        SpotifyMusicProvider provider = SpotifyMusicProvider.CreateWithHttpClient(
            client,
            Options.Create(new SpotifyOptions { ClientId = "cid", ClientSecret = "secret" }),
            dp,
            new InMemoryMusicConnectionStore(),
            new InMemoryTrackCatalogService(new InMemoryRoomDatabase([])));

        SelectedTrack track = new(Guid.NewGuid(), "Title", "Title", "Artist", null, "spotify", "abc123", 0, 15000);
        ResolvePlaybackOutcome playbackOutcome = await provider.ResolvePlaybackAsync(track);
        Assert.True(playbackOutcome is PlaybackResolutionSuccess success && success.Playback.PlaybackUri == "spotify:track:abc123");

        SelectedTrack emptyUri = new(Guid.NewGuid(), "Title", "Title", "Artist", null, "spotify", "  ", 0, 15000);
        Assert.True(await provider.ResolvePlaybackAsync(emptyUri) is PlaybackUnavailable);
    }
}
