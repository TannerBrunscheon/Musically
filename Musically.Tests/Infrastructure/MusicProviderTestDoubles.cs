using Musically.API.Game;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Musically.API.Music;
using Musically.API.Music.Spotify;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal static class MusicProviderTestFactory
{
    public static WebApplicationFactory<Program> CreateFactory(
        TestUserContext userContext,
        FakeSpotifyHttpHandler? spotifyHandler = null,
        IMusicProvider? extraProvider = null,
        string environmentName = "Development")
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            string connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB")
                ?? throw new InvalidOperationException("MUSICALLY_TEST_DB must be set to run music provider tests.");
            TestMigrationRunner.EnsureSchemaInitialized(connectionString);
            using (Npgsql.NpgsqlConnection conn = new(connectionString))
            {
                conn.Open();
                using Npgsql.NpgsqlCommand cmd = new(
                    """
                    INSERT INTO users (user_id, logto_subject, email, display_name)
                    VALUES (@UserId, @Sub, @Email, @DisplayName)
                    ON CONFLICT (user_id) DO NOTHING;
                    """,
                    conn);
                cmd.Parameters.AddWithValue("UserId", userContext.UserId);
                cmd.Parameters.AddWithValue("Sub", $"mp-test-{userContext.UserId:N}");
                cmd.Parameters.AddWithValue("Email", $"mp-test-{userContext.UserId:N}@musically.test");
                cmd.Parameters.AddWithValue("DisplayName", $"Host_{userContext.UserId:N}"[..16]);
                cmd.ExecuteNonQuery();
            }

            builder.UseSetting("DBConnectionString", connectionString);
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                (int siloPort, int gatewayPort) = EngineTestHarness.AllocateOrleansPortPair();
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Cors:AllowedOrigins:0"] = "https://musically.test",
                    ["Spotify:ClientId"] = "test-spotify-client",
                    ["Spotify:ClientSecret"] = "test-spotify-secret",
                    ["Orleans:SiloPort"] = siloPort.ToString(),
                    ["Orleans:GatewayPort"] = gatewayPort.ToString(),
                    ["Orleans:ClusterId"] = $"mp-{Guid.NewGuid():N}",
                    ["Orleans:ServiceId"] = "musically-mp"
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

    public static HttpRequestMessage CreateCsrfRequest(HttpMethod method, string path)
    {
        HttpRequestMessage request = new(method, path);
        request.Headers.Add("Origin", "https://musically.test");
        request.Headers.Add("X-Requested-With", "fetch");
        return request;
    }

    public static HttpRequestMessage CreateCsrfJsonRequest(HttpMethod method, string path, object body)
    {
        HttpRequestMessage request = CreateCsrfRequest(method, path);
        request.Content = JsonContent.Create(body);
        return request;
    }

    public static HttpResponseMessage JsonOk(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
}

internal sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(handler(request));
    }
}

internal sealed class FakeSpotifyHttpHandler : HttpMessageHandler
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
                return MusicProviderTestFactory.JsonOk(new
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
                return MusicProviderTestFactory.JsonOk(new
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
            return MusicProviderTestFactory.JsonOk(new { id = "spotify-user-42" });
        }

        if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/me/playlists", StringComparison.Ordinal))
        {
            return MusicProviderTestFactory.JsonOk(new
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
            return MusicProviderTestFactory.JsonOk(new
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

        if (uri.AbsoluteUri.StartsWith("https://api.spotify.com/v1/playlists/forbidden_pl/items", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

internal sealed class MockR2MusicProvider : IMusicProvider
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
