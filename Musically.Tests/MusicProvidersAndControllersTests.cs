using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

public sealed class MusicProvidersDatabaseFixture : IAsyncLifetime
{
    private const string SchemaName = "test_music_providers";
    private string? _adminConnectionString;

    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        _adminConnectionString = connectionString;
        await using (NpgsqlConnection adminConn = new(connectionString))
        {
            await adminConn.OpenAsync();
            try
            {
                await adminConn.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
            }
            catch (PostgresException)
            {
                // Ignore concurrent extension creation from sibling test fixtures.
            }

            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
            await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
        {
            SearchPath = $"{SchemaName},public"
        };
        DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        string repoRoot = ResolveRepoRoot();
        string v2Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V2__core_game_tables.sql"));
        string v3Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V3__room_music_source.sql"));
        string v4Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V4__sixty_second_rounds_and_dual_solve.sql"));
        string v5Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V5__unique_usernames.sql"));
        string v6Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V6__rounds_and_songs_hierarchy.sql"));
        string v7Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V7__stage_display_token.sql"));
        string v8Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V8__round_queued_tracks.sql"));
        string v9Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V9__room_moderation_and_blocklist.sql"));
        string v10Sql = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "Musically.Database", "migrations", "V10__room_options_and_reveal_speed.sql"));

        await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
        await using (NpgsqlCommand v2Cmd = new(v2Sql, schemaConn))
        {
            await v2Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v3Cmd = new(v3Sql, schemaConn))
        {
            await v3Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v4Cmd = new(v4Sql, schemaConn))
        {
            await v4Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v5Cmd = new(v5Sql, schemaConn))
        {
            await v5Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v6Cmd = new(v6Sql, schemaConn))
        {
            await v6Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v7Cmd = new(v7Sql, schemaConn))
        {
            await v7Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v8Cmd = new(v8Sql, schemaConn))
        {
            await v8Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v9Cmd = new(v9Sql, schemaConn))
        {
            await v9Cmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand v10Cmd = new(v10Sql, schemaConn))
        {
            await v10Cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        if (!string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            await using NpgsqlConnection adminConn = new(_adminConnectionString);
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
        }
    }

    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
    }
}

public sealed class MusicProvidersAndControllersTests(MusicProvidersDatabaseFixture dbFixture)
    : IClassFixture<MusicProvidersDatabaseFixture>, IAsyncLifetime
{
    private sealed class TestUserContext
    {
        public bool IsAuthenticated { get; set; }
        public Guid UserId { get; set; } = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
        public string DisplayName { get; set; } = "Provider Host";
        public bool IsAdmin { get; set; }
    }

    private sealed class TestCookieAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        TestUserContext userContext)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!userContext.IsAuthenticated)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            ClaimsIdentity identity = new(
            [
                new Claim("sub", $"sub-{userContext.UserId:N}"),
                new Claim(MusicallyClaimTypes.UserId, userContext.UserId.ToString("D")),
                new Claim(MusicallyClaimTypes.DisplayName, userContext.DisplayName),
                new Claim(MusicallyClaimTypes.IsAdmin, userContext.IsAdmin ? "true" : "false")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme)));
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class FakeSpotifyHttpHandler : HttpMessageHandler
    {
        public int RefreshCallCount { get; private set; }
        public string NextAccessToken { get; set; } = "sp-access-1";
        public string? NextRotatedRefreshToken { get; set; }
        public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            Uri uri = request.RequestUri ?? throw new InvalidOperationException("Missing request URI.");
            Requests.Add((request.Method, uri, body));

            if (uri.AbsoluteUri == "https://accounts.spotify.com/api/token")
            {
                if (body is not null && body.Contains("grant_type=authorization_code", StringComparison.Ordinal))
                {
                    return JsonResponse(new
                    {
                        access_token = NextAccessToken,
                        token_type = "Bearer",
                        scope = SpotifyOptions.DefaultScopes,
                        expires_in = 3600,
                        refresh_token = "sp-refresh-initial"
                    });
                }

                if (body is not null && body.Contains("grant_type=refresh_token", StringComparison.Ordinal))
                {
                    RefreshCallCount++;
                    return JsonResponse(new
                    {
                        access_token = NextAccessToken,
                        token_type = "Bearer",
                        scope = SpotifyOptions.DefaultScopes,
                        expires_in = 3600,
                        refresh_token = NextRotatedRefreshToken
                    });
                }
            }

            if (uri.AbsoluteUri == "https://api.spotify.com/v1/me")
            {
                return JsonResponse(new { id = "spotify-user-42" });
            }

            if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/me/playlists", StringComparison.Ordinal))
            {
                return JsonResponse(new
                {
                    items = new[]
                    {
                        new
                        {
                            id = "pl_trivia_90s",
                            name = "90s Trivia Bangers",
                            items = new { total = 2 },
                            images = new[] { new { url = "https://i.scdn.co/image/pl90s" } },
                            owner = new { display_name = "Tanner" }
                        }
                    }
                });
            }

            if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/playlists/pl_trivia_90s/items", StringComparison.Ordinal))
            {
                return JsonResponse(new
                {
                    items = new object[]
                    {
                        new
                        {
                            is_local = false,
                            item = new
                            {
                                id = "track001",
                                uri = "spotify:track:track001",
                                name = "Oliver's Army (2020 Remaster)",
                                type = "track",
                                duration_ms = 178000,
                                artists = new[] { new { name = "Elvis Costello & The Attractions" } },
                                album = new { images = new[] { new { url = "https://i.scdn.co/image/oliver" } } }
                            }
                        },
                        new
                        {
                            is_local = false,
                            item = new
                            {
                                id = "track002",
                                uri = "spotify:track:track002",
                                name = "Midnight Skyline - Radio Edit",
                                type = "track",
                                duration_ms = 24000,
                                artists = new[] { new { name = "Sample Quartet" } },
                                album = new { images = Array.Empty<object>() }
                            }
                        },
                        new
                        {
                            is_local = true,
                            item = new
                            {
                                id = "localfile",
                                uri = "spotify:local:localfile",
                                name = "Should Be Skipped",
                                type = "track",
                                duration_ms = 120000,
                                artists = new[] { new { name = "Local" } },
                                album = new { images = Array.Empty<object>() }
                            }
                        }
                    },
                    next = (string?)null
                });
            }

            if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/playlists/missing_pl/items", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/playlists/forbidden_pl/items", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(object payload) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
    }

    private sealed class MockR2MusicProvider : IMusicProvider
    {
        public static readonly Guid Track1Id = Guid.Parse("77777777-7777-4777-8777-777777777701");

        public string ProviderType => "mock_r2";
        public string DisplayName => "Mock R2 CDN";
        public bool RequiresUserConnection => false;
        public bool IsConfigured => true;

        public Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
            Guid hostUserId,
            string? externalPlaylistId,
            CancellationToken cancellationToken = default)
        {
            _ = hostUserId;
            _ = cancellationToken;

            if (string.Equals(externalPlaylistId, "empty", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<ResolvePlaylistOutcome>(
                    new PlaylistNotFoundOrInvalid(ProviderType, "Playlist is empty."));
            }

            IReadOnlyList<ResolvedMusicTrack> tracks =
            [
                new(
                    Track1Id,
                    ProviderType,
                    "r2-key-01",
                    "Starlight Boulevard (2024 Remaster)",
                    "Starlight Boulevard",
                    "Echo Valley",
                    "https://cdn.musically.test/art/starlight.jpg",
                    "https://r2.musically.test/raw/starlight.mp3",
                    "https://r2.musically.test/raw/starlight.mp3",
                    1500,
                    30000)
            ];

            return Task.FromResult<ResolvePlaylistOutcome>(new PlaylistResolutionSuccess(tracks));
        }

        public Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
            SelectedTrack track,
            CancellationToken cancellationToken = default)
        {
            _ = cancellationToken;
            return Task.FromResult<ResolvePlaybackOutcome>(
                new PlaybackResolutionSuccess(
                    new ResolvedPlayback(
                        ProviderType,
                        $"https://r2.musically.test/signed/{track.TrackId:N}.mp3?sig=demo",
                        1500,
                        30000)));
        }
    }

    public async Task InitializeAsync()
    {
        if (dbFixture.DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static WebApplicationFactory<Program> CreateFactory(
        TestUserContext userContext,
        FakeSpotifyHttpHandler? spotifyHandler = null,
        IMusicProvider? extraProvider = null,
        string environmentName = "Development")
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DBConnectionString"] = null,
                    ["Cors:AllowedOrigins:0"] = "https://musically.test",
                    ["Spotify:ClientId"] = "test-spotify-client",
                    ["Spotify:ClientSecret"] = "test-spotify-secret"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddSingleton(userContext);
                if (spotifyHandler is not null)
                {
                    services.AddHttpClient(SpotifyMusicProvider.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => spotifyHandler);
                }

                if (extraProvider is not null)
                {
                    services.AddSingleton(extraProvider);
                }

                const string testScheme = "TestCookie";
                services.AddAuthentication(options =>
                    {
                        options.DefaultScheme = testScheme;
                        options.DefaultAuthenticateScheme = testScheme;
                        options.DefaultChallengeScheme = testScheme;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(testScheme, _ => { });
            });
        });
    }

    [Fact]
    public async Task MediaController_StreamsWhitelistedMp3s_Supports206Range_AndRejectsUnknownOrTraversal()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        await using WebApplicationFactory<Program> factory = CreateFactory(userContext);
        using HttpClient client = factory.CreateClient();

        // 1. All 5 bundled demo MP3 tracks return 200 audio/mpeg
        foreach (CatalogTrackRecord demo in LocalDemoTrackCatalog.Tracks)
        {
            HttpResponseMessage fullResp = await client.GetAsync($"/media/{demo.TrackId:D}");
            Assert.Equal(HttpStatusCode.OK, fullResp.StatusCode);
            Assert.Equal("audio/mpeg", fullResp.Content.Headers.ContentType?.MediaType);
            byte[] payload = await fullResp.Content.ReadAsByteArrayAsync();
            Assert.True(payload.Length > 10_000, $"Expected >10KB MP3 payload for {demo.TrackId:D}, got {payload.Length} bytes.");
        }

        // 2. HTTP Range request returns 206 Partial Content with exact byte slice
        using HttpRequestMessage rangeReq = new(HttpMethod.Get, "/media/00000000-0000-4000-8000-000000000001");
        rangeReq.Headers.Range = new RangeHeaderValue(0, 1023);
        HttpResponseMessage rangeResp = await client.SendAsync(rangeReq);
        Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
        Assert.Equal("audio/mpeg", rangeResp.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(rangeResp.Content.Headers.ContentRange);
        Assert.Equal(0, rangeResp.Content.Headers.ContentRange!.From);
        Assert.Equal(1023, rangeResp.Content.Headers.ContentRange.To);
        byte[] slice = await rangeResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(1024, slice.Length);

        // 3. Unknown GUID and path traversal attempts return 404
        HttpResponseMessage unknownGuidResp = await client.GetAsync($"/media/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.NotFound, unknownGuidResp.StatusCode);

        HttpResponseMessage traversalResp = await client.GetAsync("/media/..%2Fappsettings.json");
        Assert.Equal(HttpStatusCode.NotFound, traversalResp.StatusCode);

        HttpResponseMessage nonGuidResp = await client.GetAsync("/media/00000000-0000-4000-8000-000000000001.mp3");
        Assert.Equal(HttpStatusCode.NotFound, nonGuidResp.StatusCode);
    }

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
        Assert.IsType<SpotifyConnectInvalidReturnUrl>(badConnect.Value);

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
        Assert.IsType<SpotifyCallbackInvalidState>(wrongUserOutcome.Value);

        // 4. Missing or mismatched correlation nonce rejected
        SpotifyCallbackOutcome missingNonceOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            expectedNonce: null);
        Assert.IsType<SpotifyCallbackInvalidState>(missingNonceOutcome.Value);

        SpotifyCallbackOutcome wrongNonceOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            expectedNonce: "wrong-nonce");
        Assert.IsType<SpotifyCallbackInvalidState>(wrongNonceOutcome.Value);

        // 5. Expired state rejected
        time.Advance(TimeSpan.FromMinutes(11));
        SpotifyCallbackOutcome expiredOutcome = await provider.CompleteCallbackAsync(
            userId,
            "auth-code-1",
            rawState,
            error: null,
            callbackUri,
            redirect.Nonce);
        Assert.IsType<SpotifyCallbackInvalidState>(expiredOutcome.Value);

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

        // 6. Token refresh persists rotated refresh token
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
    public async Task MusicController_Endpoints_EnforceAuthCsrfOAuthAndReturnPlaylists()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        FakeSpotifyHttpHandler handler = new();
        await using WebApplicationFactory<Program> factory = CreateFactory(userContext, handler);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        });

        // 1. Anonymous GET /api/music/providers -> local connected=true, spotify connected=false
        List<MusicProviderDescriptor>? anonProviders =
            await client.GetFromJsonAsync<List<MusicProviderDescriptor>>("/api/music/providers");
        Assert.NotNull(anonProviders);
        Assert.Contains(anonProviders, p => p.ProviderType == "local" && p.Configured && p.Connected);
        Assert.Contains(anonProviders, p => p.ProviderType == "spotify" && p.Configured && !p.Connected);

        // 2. Anonymous connect/token/playlists/disconnect -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/connect")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/token")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/playlists")).StatusCode);

        // 3. Authenticated connect validates returnUrl and normalizes localhost -> 127.0.0.1 in Dev
        userContext.IsAuthenticated = true;
        HttpResponseMessage badConnect = await client.GetAsync("/api/music/spotify/connect?returnUrl=//evil.com");
        Assert.Equal(HttpStatusCode.BadRequest, badConnect.StatusCode);

        HttpResponseMessage connectResp = await client.GetAsync("/api/music/spotify/connect?returnUrl=/host");
        Assert.Equal(HttpStatusCode.Redirect, connectResp.StatusCode);
        Uri authRedirect = connectResp.Headers.Location!;
        Assert.Equal("accounts.spotify.com", authRedirect.Host);
        Dictionary<string, StringValues> query = QueryHelpers.ParseQuery(authRedirect.Query);
        Assert.Equal("http://127.0.0.1:8080/api/music/spotify/callback", query["redirect_uri"].ToString());
        string state = query["state"].ToString();

        // 4. Missing correlation cookie or tampered state returns 400 invalid_oauth_state
        using (HttpClient noCookieClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        }))
        {
            HttpResponseMessage missingCookieResp = await noCookieClient.GetAsync(
                $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}");
            Assert.Equal(HttpStatusCode.BadRequest, missingCookieResp.StatusCode);

            HttpResponseMessage tamperedResp = await noCookieClient.GetAsync(
                "/api/music/spotify/callback?code=abc&state=tampered");
            Assert.Equal(HttpStatusCode.BadRequest, tamperedResp.StatusCode);
        }

        // 5. Valid callback with matching correlation cookie exchanges code and redirects to /host?spotifyConnected=1
        HttpResponseMessage callbackResp = await client.GetAsync(
            $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, callbackResp.StatusCode);
        Assert.Equal("/host?spotifyConnected=1", callbackResp.Headers.Location?.ToString());

        // 5b. Replaying the same callback state after cookie clearance returns 400 invalid_oauth_state
        HttpResponseMessage replayResp = await client.GetAsync(
            $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.BadRequest, replayResp.StatusCode);

        // 6. Providers now reports spotify connected=true
        List<MusicProviderDescriptor>? linkedProviders =
            await client.GetFromJsonAsync<List<MusicProviderDescriptor>>("/api/music/providers");
        Assert.NotNull(linkedProviders);
        Assert.Contains(linkedProviders, p => p.ProviderType == "spotify" && p.Connected);

        // 7. Token and playlists endpoints return expected payloads
        using JsonDocument tokenDoc = JsonDocument.Parse(await (await client.GetAsync("/api/music/spotify/token")).Content.ReadAsStringAsync());
        Assert.Equal("sp-access-1", tokenDoc.RootElement.GetProperty("accessToken").GetString());

        List<SpotifyPlaylistSummary>? playlists =
            await client.GetFromJsonAsync<List<SpotifyPlaylistSummary>>("/api/music/spotify/playlists");
        Assert.NotNull(playlists);
        SpotifyPlaylistSummary playlist = Assert.Single(playlists);
        Assert.Equal("pl_trivia_90s", playlist.Id);
        Assert.Equal("90s Trivia Bangers", playlist.Name);
        Assert.Equal(2, playlist.TrackCount);

        // 8. DELETE disconnect requires CSRF headers and clears connection
        using (HttpRequestMessage noCsrf = new(HttpMethod.Delete, "/api/music/spotify/disconnect"))
        {
            noCsrf.Headers.Add("Origin", "http://localhost:8080");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(noCsrf)).StatusCode);
        }

        using (HttpRequestMessage validDisconnect = new(HttpMethod.Delete, "/api/music/spotify/disconnect"))
        {
            validDisconnect.Headers.Add("Origin", "http://localhost:8080");
            validDisconnect.Headers.Add("X-Requested-With", "fetch");
            HttpResponseMessage disconnectResp = await client.SendAsync(validDisconnect);
            Assert.Equal(HttpStatusCode.OK, disconnectResp.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/music/spotify/token")).StatusCode);
    }

    [Fact]
    public async Task TracksController_EnforcesAdminOnlyPolicy_AndSanitizesCrudPayloads()
    {
        TestUserContext userContext = new() { IsAuthenticated = false, IsAdmin = false };
        await using WebApplicationFactory<Program> factory = CreateFactory(userContext);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://musically.test")
        });

        // 1. Anonymous receives 401 on GET and POST
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/tracks")).StatusCode);
        using (HttpRequestMessage anonPost = CreateCsrfJsonRequest(HttpMethod.Post, "/api/tracks", new { rawTitle = "Test", artistName = "Artist" }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anonPost)).StatusCode);
        }

        // 2. Authenticated non-admin receives 403 Forbidden on ALL /api/tracks endpoints
        userContext.IsAuthenticated = true;
        userContext.IsAdmin = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/tracks")).StatusCode);

        using (HttpRequestMessage nonAdminPost = CreateCsrfJsonRequest(HttpMethod.Post, "/api/tracks", new { rawTitle = "Test", artistName = "Artist" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminPost)).StatusCode);
        }

        using (HttpRequestMessage nonAdminPatch = CreateCsrfJsonRequest(HttpMethod.Patch, $"/api/tracks/{Guid.NewGuid():D}", new { isActive = false }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminPatch)).StatusCode);
        }

        using (HttpRequestMessage nonAdminDelete = CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{Guid.NewGuid():D}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminDelete)).StatusCode);
        }

        // 3. Authenticated admin can list, create (with TitleSanitizer), patch, and delete
        userContext.IsAdmin = true;
        List<CatalogTrackRecord>? initialTracks = await client.GetFromJsonAsync<List<CatalogTrackRecord>>("/api/tracks");
        Assert.NotNull(initialTracks);
        Assert.Equal(5, initialTracks.Count);

        using HttpRequestMessage createReq = CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/api/tracks",
            new
            {
                providerType = "local",
                rawTitle = "Oliver's Army (2020 Remaster)",
                artistName = "Elvis Costello",
                audioUrl = "/media/oliver",
                durationMs = 30000
            });
        HttpResponseMessage createResp = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        CatalogTrackRecord? created = await createResp.Content.ReadFromJsonAsync<CatalogTrackRecord>();
        Assert.NotNull(created);
        Assert.Equal("Oliver's Army", created.CleanTitle);

        using HttpRequestMessage patchReq = CreateCsrfJsonRequest(
            HttpMethod.Patch,
            $"/api/tracks/{created.TrackId:D}",
            new
            {
                rawTitle = "Electric Harbor - Live",
                isActive = false
            });
        HttpResponseMessage patchResp = await client.SendAsync(patchReq);
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        CatalogTrackRecord? updated = await patchResp.Content.ReadFromJsonAsync<CatalogTrackRecord>();
        Assert.NotNull(updated);
        Assert.Equal("Electric Harbor", updated.CleanTitle);
        Assert.False(updated.IsActive);

        using HttpRequestMessage deleteReq = CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{created.TrackId:D}");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(deleteReq)).StatusCode);

        using HttpRequestMessage deleteAgainReq = CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{created.TrackId:D}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(deleteAgainReq)).StatusCode);
    }

    [Fact]
    public async Task GameHub_SupportsCustomMockProviderAndSpotifyWithoutHubOrTickChanges_AndHidesPlaybackFromPlayers()
    {
        TestUserContext userContext = new() { IsAuthenticated = true };
        FakeSpotifyHttpHandler spotifyHandler = new();
        MockR2MusicProvider mockR2Provider = new();

        await using WebApplicationFactory<Program> factory = CreateFactory(
            userContext,
            spotifyHandler,
            extraProvider: mockR2Provider);

        // 1. Custom mock IMusicProvider ("mock_r2") works end-to-end with zero GameHub/RoomTickHostedService changes
        TaskCompletionSource<(Guid RoundId, string Provider, string Uri, int StartOffsetMs, int DurationMs)> mockLoadTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<RoomSyncSnapshotDto> playerSyncTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool playerReceivedLoadTrack = false;

        await using HubConnection hostConn = CreateWsConnection(factory);
        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, provider, uri, startOffsetMs, durationMs) =>
        {
            mockLoadTcs.TrySetResult((roundId, provider, uri, startOffsetMs, durationMs));
        });

        await hostConn.StartAsync();
        CreateRoomResultDto r2Room = await hostConn.InvokeAsync<CreateRoomResultDto>("CreateRoom", "R2 Host", 5, "mock_r2", "playlist-xyz");

        userContext.IsAuthenticated = false;
        await using HubConnection playerConn = CreateWsConnection(factory);
        playerConn.On<Guid, string, string, int, int>("LoadTrack", (_, _, _, _, _) =>
        {
            playerReceivedLoadTrack = true;
        });
        playerConn.On<RoomSyncSnapshotDto>("FullStateSync", snap =>
        {
            playerSyncTcs.TrySetResult(snap);
        });

        await playerConn.StartAsync();
        string playerSid = Guid.NewGuid().ToString("D");
        await playerConn.InvokeAsync("JoinRoomAsPlayer", r2Room.RoomCode, playerSid, "Guest Listener");
        await playerSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        userContext.IsAuthenticated = true;
        await hostConn.InvokeAsync("StartNextRound", r2Room.RoomCode, r2Room.HostToken);
        (Guid r2RoundId, string r2Provider, string r2Uri, int r2StartOffset, int r2Duration) =
            await mockLoadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEqual(Guid.Empty, r2RoundId);
        Assert.Equal("mock_r2", r2Provider);
        Assert.Equal($"https://r2.musically.test/signed/{MockR2MusicProvider.Track1Id:N}.mp3?sig=demo", r2Uri);
        Assert.Equal(1500, r2StartOffset);
        Assert.Equal(30000, r2Duration);
        Assert.False(playerReceivedLoadTrack);

        // Player reconnect FullStateSync must NEVER expose HostPlaybackProvider or HostPlaybackUri
        TaskCompletionSource<RoomSyncSnapshotDto> playerRejoinSyncTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using HubConnection playerRejoinConn = CreateWsConnection(factory);
        playerRejoinConn.On<RoomSyncSnapshotDto>("FullStateSync", snap => playerRejoinSyncTcs.TrySetResult(snap));
        await playerRejoinConn.StartAsync();
        await playerRejoinConn.InvokeAsync("JoinRoomAsPlayer", r2Room.RoomCode, playerSid, "Guest Listener");
        RoomSyncSnapshotDto rejoinSnap = await playerRejoinSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(rejoinSnap.HostPlaybackProvider);
        Assert.Null(rejoinSnap.HostPlaybackUri);
        Assert.Null(rejoinSnap.HostStartOffsetMs);
        Assert.Null(rejoinSnap.HostLastKnownAudioOffsetMs);

        // 2. Link Spotify via HTTP callback, create a Spotify room, and start round -> LoadTrack("spotify", "spotify:track:...", ...)
        using HttpClient httpClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        });
        HttpResponseMessage connectResp = await httpClient.GetAsync("/api/music/spotify/connect?returnUrl=/host");
        string oauthState = QueryHelpers.ParseQuery(connectResp.Headers.Location!.Query)["state"].ToString();
        HttpResponseMessage cbResp = await httpClient.GetAsync($"/api/music/spotify/callback?code=ok&state={Uri.EscapeDataString(oauthState)}");
        Assert.Equal(HttpStatusCode.Redirect, cbResp.StatusCode);

        TaskCompletionSource<(string Provider, string Uri, int StartOffsetMs, int DurationMs)> spotifyLoadTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using HubConnection spotifyHostConn = CreateWsConnection(factory);
        spotifyHostConn.On<Guid, string, string, int, int>("LoadTrack", (_, provider, uri, startOffsetMs, durationMs) =>
        {
            spotifyLoadTcs.TrySetResult((provider, uri, startOffsetMs, durationMs));
        });
        await spotifyHostConn.StartAsync();

        CreateRoomResultDto spRoom = await spotifyHostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateRoom",
            "Spotify Host",
            5,
            "spotify",
            "pl_trivia_90s");
        await spotifyHostConn.InvokeAsync("StartNextRound", spRoom.RoomCode, spRoom.HostToken);

        (string spProvider, string spUri, int spOffset, int spDuration) =
            await spotifyLoadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("spotify", spProvider);
        Assert.StartsWith("spotify:track:", spUri, StringComparison.Ordinal);
        Assert.True(spOffset >= 0);
        Assert.True(spDuration > 0);
    }

    [Fact]
    public async Task GameHub_CreateGameRoom_ShortPlaylistPerRound_CapsEffectiveSongsCountWithoutDuplicatingTracks()
    {
        TestUserContext userContext = new() { IsAuthenticated = true };
        FakeSpotifyHttpHandler spotifyHandler = new();
        MockR2MusicProvider mockR2Provider = new();
        await using WebApplicationFactory<Program> factory = CreateFactory(
            userContext,
            spotifyHandler,
            extraProvider: mockR2Provider);

        await using HubConnection hostConn = CreateWsConnection(factory);
        TaskCompletionSource<RoomSyncSnapshotDto> hostSyncTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hostConn.On<RoomSyncSnapshotDto>("FullStateSync", snap => hostSyncTcs.TrySetResult(snap));
        await hostConn.StartAsync();

        RoundConfigInputDto[] configs =
        [
            new(1, "local", null, "Demo Pack", 5),
            new(2, "mock_r2", "short-playlist", "Short R2 Pack", 5),
        ];

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "HierarchyHost",
            2,
            5,
            "local",
            null,
            configs,
            ScoringMode.Relative);

        await hostConn.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken);
        RoomSyncSnapshotDto snapshot = await hostSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, snapshot.TotalRounds);
        Assert.Equal(5, snapshot.SongsPerRound);
        Assert.Equal(ScoringMode.Relative, snapshot.ScoringMode);
        Assert.NotNull(snapshot.RoundPlans);
        Assert.Equal(2, snapshot.RoundPlans!.Count);

        RoomRoundPlanDto r1Plan = snapshot.RoundPlans[0];
        RoomRoundPlanDto r2Plan = snapshot.RoundPlans[1];
        Assert.Equal("local", r1Plan.ProviderType);
        Assert.False(r1Plan.IsCappedToPlaylist);
        Assert.Equal(5, r1Plan.EffectiveSongsCount);

        Assert.Equal("mock_r2", r2Plan.ProviderType);
        Assert.Equal("Short R2 Pack", r2Plan.PlaylistName);
        Assert.Equal(5, r2Plan.ConfiguredSongsCount);
        Assert.True(r2Plan.EffectiveSongsCount < 5);
        Assert.True(r2Plan.IsCappedToPlaylist);

        RoomScoreboardsDto boards = await hostConn.InvokeAsync<RoomScoreboardsDto>("GetRoomScoreboards", room.RoomCode);
        Assert.Equal(room.RoomCode, boards.RoomCode);
        Assert.Empty(boards.PrimaryLeaderboard);
    }

    [Fact]
    public async Task Postgres17_LocalDemoSeeder_SpotifyEncryptionUpsert_CatalogCrud_AndRoomProviderSelection_WorkEndToEnd()
    {
        if (dbFixture.DataSource is null)
        {
            return;
        }

        // 1. LocalDemoTrackSeeder idempotently seeds 5 demo tracks (ON CONFLICT DO NOTHING)
        PostgresTrackCatalogService catalogService = new(dbFixture.DataSource);
        LocalDemoTrackSeeder seeder = new(catalogService);
        await seeder.StartAsync(CancellationToken.None);
        await seeder.StartAsync(CancellationToken.None);

        IReadOnlyList<CatalogTrackRecord> seededLocal = await catalogService.ListTracksAsync("local", isActive: true);
        Assert.Equal(5, seededLocal.Count);

        // 2. Seed host user + DataProtection persisted in Postgres
        UserSyncService userSync = new(dbFixture.DataSource, Options.Create(new AuthOptions()));
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "pg-spotify-host"),
                new Claim("email", "spotify-host@musically.test"),
                new Claim("email_verified", "true"),
                new Claim("name", "PG Host")
            ],
            "oidc")),
            CancellationToken.None);

        ServiceCollection dpServices = new();
        dpServices.AddLogging();
        dpServices.AddSingleton(dbFixture.DataSource);
        dpServices.AddDataProtection().SetApplicationName("MusicallyPgMusicTest").PersistKeysToPostgres(dpServices);
        await using ServiceProvider dpProvider = dpServices.BuildServiceProvider();
        IDataProtectionProvider dataProtection = dpProvider.GetRequiredService<IDataProtectionProvider>();

        // 3. SpotifyMusicProvider stores IDataProtector-encrypted refresh token in user_music_connections & upserts tracks with audio_url = NULL
        FakeSpotifyHttpHandler spotifyHandler = new();
        using HttpClient spotifyHttp = new(spotifyHandler);
        PostgresMusicConnectionStore pgConnections = new(dbFixture.DataSource);
        SpotifyMusicProvider spotifyProvider = SpotifyMusicProvider.CreateWithHttpClient(
            spotifyHttp,
            Options.Create(new SpotifyOptions { ClientId = "pg-cid", ClientSecret = "pg-secret" }),
            dataProtection,
            pgConnections,
            catalogService);

        const string callbackUri = "http://127.0.0.1:8080/api/music/spotify/callback";
        SpotifyConnectRedirect connectRedirect = Assert.IsType<SpotifyConnectRedirect>(
            spotifyProvider.BeginConnect(host.UserId, "/host", callbackUri).Value);
        string state = QueryHelpers.ParseQuery(new Uri(connectRedirect.AuthorizationUrl).Query)["state"].ToString();
        SpotifyCallbackSuccess callbackSuccess = Assert.IsType<SpotifyCallbackSuccess>(
            (await spotifyProvider.CompleteCallbackAsync(host.UserId, "pg-code", state, null, callbackUri, connectRedirect.Nonce)).Value);
        Assert.Equal("/host", callbackSuccess.ReturnUrl);

        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            string? dbEncryptedToken = await conn.ExecuteScalarAsync<string>(
                "SELECT encrypted_refresh_token FROM user_music_connections WHERE user_id = @UserId AND provider_type = 'spotify';",
                new { host.UserId });
            Assert.False(string.IsNullOrWhiteSpace(dbEncryptedToken));
            Assert.NotEqual("sp-refresh-initial", dbEncryptedToken);

            IDataProtector protector = dataProtection.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose);
            Assert.Equal("sp-refresh-initial", protector.Unprotect(dbEncryptedToken));
        }

        // Import playlist twice -> ON CONFLICT (provider_type, external_track_id) updates without duplicate rows, audio_url stays NULL
        PlaylistResolutionSuccess firstImport = Assert.IsType<PlaylistResolutionSuccess>(
            (await spotifyProvider.ResolvePlaylistTracksAsync(host.UserId, "pl_trivia_90s")).Value);
        PlaylistResolutionSuccess secondImport = Assert.IsType<PlaylistResolutionSuccess>(
            (await spotifyProvider.ResolvePlaylistTracksAsync(host.UserId, "pl_trivia_90s")).Value);

        Assert.Equal(2, firstImport.Tracks.Count);
        Assert.Equal(2, secondImport.Tracks.Count);
        Assert.Equal(
            firstImport.Tracks.Select(t => t.TrackId).OrderBy(id => id),
            secondImport.Tracks.Select(t => t.TrackId).OrderBy(id => id));

        IReadOnlyList<CatalogTrackRecord> spotifyTracks = await catalogService.ListTracksAsync("spotify");
        Assert.Equal(2, spotifyTracks.Count);
        Assert.All(spotifyTracks, t => Assert.Null(t.AudioUrl));

        // Insert a decoy Spotify track from an unrelated playlist to prove playlist_track_ids scoping across recovery
        CatalogTrackRecord decoyOtherPlaylistTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.CreateTrackAsync(new CreateTrackInput(
                "spotify",
                "spotify:track:decoy_other_playlist",
                "Decoy Other Playlist Track",
                "Decoy Other Playlist Track",
                "Other Band",
                null,
                null,
                0,
                30000,
                true))).Value);

        // 4. Create Spotify room via RoomEngineService -> rooms.provider_type='spotify' & StartNextRound draws ONLY spotify tracks
        PostgresStoreBundle stores = new(dbFixture.DataSource);
        LocalDemoMusicProvider localProvider = new(catalogService);
        MusicProviderRegistry registry = new([localProvider, spotifyProvider]);
        ConcurrentQueue<string> loadedProviders = new();
        RoomEngineService engine = new(
            stores.RoomCreation,
            stores.RoomMembership,
            stores.RoomRoster,
            stores.RoundStore,
            stores.PlaybackState,
            stores.RoomLifecycle,
            stores.Moderation,
            stores.PlayerPresence,
            stores.RoomRecovery,
            new NoOpSolveEventSink(),
            new RecordingHubContext(loadedProviders),
            null,
            TimeProvider.System,
            "pg-music-node",
            registry);

        CreateRoomResultDto spRoom = await engine.CreateRoomAsync(
            host.UserId,
            "PG Host",
            5,
            "conn-pg-host",
            providerType: "spotify",
            externalPlaylistId: "pl_trivia_90s");

        Guid[] expectedPlaylistIds = firstImport.Tracks.Select(t => t.TrackId).OrderBy(id => id).ToArray();

        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            RoomProviderDbRow roomRow =
                await conn.QuerySingleAsync<RoomProviderDbRow>(
                    """
                    SELECT
                        provider_type AS ProviderType,
                        external_playlist_id AS ExternalPlaylistId,
                        playlist_track_ids AS PlaylistTrackIds
                    FROM rooms
                    WHERE room_code = @RoomCode;
                    """,
                    new { spRoom.RoomCode });
            Assert.Equal("spotify", roomRow.ProviderType);
            Assert.Equal("pl_trivia_90s", roomRow.ExternalPlaylistId);
            Assert.NotNull(roomRow.PlaylistTrackIds);
            Assert.Equal(expectedPlaylistIds, roomRow.PlaylistTrackIds.OrderBy(id => id).ToArray());
        }

        // 4b. Cold Lobby rehydration via RecoverHostTokenAsync preserves ProviderType, ExternalPlaylistId, and PlaylistTrackIds
        ConcurrentQueue<string> coldLoadedProviders = new();
        using (RoomEngineService coldEngine = new(
            stores.RoomCreation,
            stores.RoomMembership,
            stores.RoomRoster,
            stores.RoundStore,
            stores.PlaybackState,
            stores.RoomLifecycle,
            stores.Moderation,
            stores.PlayerPresence,
            stores.RoomRecovery,
            new NoOpSolveEventSink(),
            new RecordingHubContext(coldLoadedProviders),
            null,
            TimeProvider.System,
            "pg-cold-node",
            registry))
        {
            // Simulate cold player join before host recovery too
            string coldPlayerSid = Guid.NewGuid().ToString("D");
            PlayerJoinResult coldPlayerJoin = await coldEngine.JoinRoomAsPlayerAsync(
                spRoom.RoomCode,
                coldPlayerSid,
                null,
                "Cold Player",
                "conn-cold-player");
            Assert.Null(coldPlayerJoin.Snapshot.HostPlaybackProvider);
            Assert.Null(coldPlayerJoin.Snapshot.HostPlaybackUri);

            (CreateRoomResultDto recoveredCreds, _) = await coldEngine.RecoverHostTokenAsync(
                spRoom.RoomCode,
                host.UserId,
                "conn-cold-host");
            spRoom = recoveredCreds;

            Assert.True(coldEngine.TryGetRoom(spRoom.RoomCode, out RoomRuntimeState? coldState));
            Assert.NotNull(coldState);
            Assert.Equal("spotify", coldState.ProviderType);
            Assert.Equal("pl_trivia_90s", coldState.ExternalPlaylistId);
            Assert.NotNull(coldState.PlaylistTrackIds);
            Assert.Equal(expectedPlaylistIds, coldState.PlaylistTrackIds.OrderBy(id => id).ToArray());

            await coldEngine.StartNextRoundAsync(spRoom.RoomCode, host.UserId, spRoom.HostToken);
            Assert.NotNull(coldState.CurrentRound);
            Assert.Equal("spotify", coldState.CurrentRound.ProviderType);
            Assert.Contains(coldState.CurrentRound.TrackId, expectedPlaylistIds);
            Assert.NotEqual(decoyOtherPlaylistTrack.TrackId, coldState.CurrentRound.TrackId);
            Assert.Equal("spotify", Assert.Single(coldLoadedProviders));
        }

        // 4c. Crash recovery via ClaimAbandonedActiveRoomsAsync preserves ProviderType, ExternalPlaylistId, and PlaylistTrackIds
        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = @Stale WHERE room_code = @RoomCode;",
                new { Stale = DateTime.UtcNow.AddSeconds(-15), spRoom.RoomCode });
        }

        ConcurrentQueue<string> crashLoadedProviders = new();
        using RoomEngineService crashRecoveryEngine = new(
            stores.RoomCreation,
            stores.RoomMembership,
            stores.RoomRoster,
            stores.RoundStore,
            stores.PlaybackState,
            stores.RoomLifecycle,
            stores.Moderation,
            stores.PlayerPresence,
            stores.RoomRecovery,
            new NoOpSolveEventSink(),
            new RecordingHubContext(crashLoadedProviders),
            null,
            TimeProvider.System,
            "pg-crash-recovery-node",
            registry);

        await crashRecoveryEngine.ProcessHeartbeatAndRecoveryAsync();
        Assert.True(crashRecoveryEngine.TryGetRoom(spRoom.RoomCode, out RoomRuntimeState? runtimeState));
        Assert.NotNull(runtimeState?.CurrentRound);
        Assert.Equal("spotify", runtimeState.ProviderType);
        Assert.Equal("pl_trivia_90s", runtimeState.ExternalPlaylistId);
        Assert.NotNull(runtimeState.PlaylistTrackIds);
        Assert.Equal(expectedPlaylistIds, runtimeState.PlaylistTrackIds.OrderBy(id => id).ToArray());
        Assert.Equal("spotify", runtimeState.CurrentRound.ProviderType);
        Assert.StartsWith("spotify:track:", runtimeState.CurrentRound.PlaybackUri, StringComparison.Ordinal);

        // 5. PostgresTrackCatalogService CRUD & FK 409 conflict guard
        CatalogTrackRecord createdTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.CreateTrackAsync(new CreateTrackInput(
                "local",
                null,
                "Paper Lanterns (Bonus Version)",
                null,
                "glass & cedar",
                null,
                "/media/custom-paper",
                0,
                30000,
                true))).Value);
        Assert.Equal("Paper Lanterns", createdTrack.CleanTitle);

        CatalogTrackRecord patchedTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.UpdateTrackAsync(createdTrack.TrackId, new UpdateTrackInput(IsActive: false))).Value);
        Assert.False(patchedTrack.IsActive);

        Assert.IsType<DeletedTrackResult>((await catalogService.DeleteTrackAsync(createdTrack.TrackId)).Value);

        // Track used by the round above cannot be deleted due to rounds FK -> TrackConflict
        Assert.IsType<TrackConflict>((await catalogService.DeleteTrackAsync(runtimeState.CurrentRound.TrackId)).Value);
    }

    private sealed class RoomProviderDbRow
    {
        public string ProviderType { get; init; } = string.Empty;
        public string? ExternalPlaylistId { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
    }

    private sealed class RecordingHubContext(ConcurrentQueue<string> loadedProviders)
        : Microsoft.AspNetCore.SignalR.IHubContext<GameHub, IGameClient>
    {
        public Microsoft.AspNetCore.SignalR.IHubClients<IGameClient> Clients { get; } = new RecordingClients(loadedProviders);
        public Microsoft.AspNetCore.SignalR.IGroupManager Groups => throw new NotSupportedException();

        private sealed class RecordingClients(ConcurrentQueue<string> loadedProviders)
            : Microsoft.AspNetCore.SignalR.IHubClients<IGameClient>
        {
            private readonly IGameClient _client = new RecordingClient(loadedProviders);
            public IGameClient All => _client;
            public IGameClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => _client;
            public IGameClient Client(string connectionId) => _client;
            public IGameClient Clients(IReadOnlyList<string> connectionIds) => _client;
            public IGameClient Group(string groupName) => _client;
            public IGameClient Groups(IReadOnlyList<string> groupNames) => _client;
            public IGameClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => _client;
            public IGameClient User(string userId) => _client;
            public IGameClient Users(IReadOnlyList<string> userIds) => _client;
        }

        private sealed class RecordingClient(ConcurrentQueue<string> loadedProviders) : IGameClient
        {
            public Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs)
            {
                loadedProviders.Enqueue(providerType);
                return Task.CompletedTask;
            }

            public Task PlayerSolvedNotification(
                Guid playerId,
                string displayName,
                string target,
                int pointsAwarded,
                int totalScore,
                int solveTimeMs,
                bool fullySolved) => Task.CompletedTask;
            public Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers) => Task.CompletedTask;
            public Task RoundStarted(
                Guid roundId,
                int roundNumber,
                int totalRounds,
                string initialTitleMask,
                string initialArtistMask,
                int durationMs) => Task.CompletedTask;
            public Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals) => Task.CompletedTask;
            public Task RoundPaused(Guid roundId, int elapsedMs) => Task.CompletedTask;
            public Task RoundResumed(Guid roundId, int elapsedMs) => Task.CompletedTask;
            public Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard) => Task.CompletedTask;
            public Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard) => Task.CompletedTask;
            public Task GuessAccepted(
                Guid roundId,
                string target,
                int pointsAwarded,
                int totalScore,
                int rankInRound,
                bool fullySolved) => Task.CompletedTask;
            public Task GuessRejected(Guid roundId, string reason, int cooldownMs) => Task.CompletedTask;
            public Task FullStateSync(RoomSyncSnapshotDto snapshot) => Task.CompletedTask;
        }
    }

    private static HttpRequestMessage CreateCsrfRequest(HttpMethod method, string path)
    {
        HttpRequestMessage request = new(method, path);
        request.Headers.Add("Origin", "https://musically.test");
        request.Headers.Add("X-Requested-With", "fetch");
        return request;
    }

    private static HttpRequestMessage CreateCsrfJsonRequest(HttpMethod method, string path, object body)
    {
        HttpRequestMessage request = CreateCsrfRequest(method, path);
        request.Content = JsonContent.Create(body);
        return request;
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
                return JsonOk(new { access_token = "tok-1", expires_in = 3600 });
            }

            if (req.RequestUri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/me/playlists", StringComparison.Ordinal))
            {
                requestedPages++;
                if (requestedPages == 1)
                {
                    object[] items = Enumerable.Range(1, 50)
                        .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                        .ToArray();
                    return JsonOk(new { items, next = "https://api.spotify.com/v1/me/playlists?offset=50&limit=50" });
                }

                if (requestedPages == 2)
                {
                    object[] items = Enumerable.Range(50, 50) // pl-50 intentionally duplicated across pages
                        .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                        .ToArray();
                    return JsonOk(new { items, next = "https://api.spotify.com/v1/me/playlists?offset=100&limit=50" });
                }

                // Page 3 includes an untrusted non-Spotify next URL that must be ignored
                object[] finalItems = Enumerable.Range(100, 5)
                    .Select(i => (object)new { id = $"pl-{i}", name = $"Playlist {i}", tracks = new { total = i } })
                    .ToArray();
                return JsonOk(new { items = finalItems, next = "https://evil.example/v1/me/playlists?offset=150" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        SpotifyMusicProvider provider = SpotifyMusicProvider.CreateWithHttpClient(
            httpClient, options, dp, connectionStore, catalogService, time);

        SpotifyPlaylistsOutcome outcome = await provider.GetPlaylistsAsync(userId);
        SpotifyPlaylistsSuccess success = Assert.IsType<SpotifyPlaylistsSuccess>(outcome.Value);
        Assert.Equal(3, requestedPages);
        Assert.Equal(104, success.Playlists.Count); // 1..104 unique IDs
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
                return JsonOk(new { access_token = "tok-2", expires_in = 3600 });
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
                return JsonOk(new { items, next });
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

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(handler(request));
        }
    }

    private static HttpResponseMessage JsonOk(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json")
        };

    private static HubConnection CreateWsConnection(WebApplicationFactory<Program> factory) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/game"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = async (wsContext, ct) =>
                {
                    Microsoft.AspNetCore.TestHost.WebSocketClient wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req => req.Headers.Origin = "https://musically.test";
                    return await wsClient.ConnectAsync(wsContext.Uri, ct);
                };
            })
            .Build();
}
