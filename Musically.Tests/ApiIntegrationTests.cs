using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;

namespace Musically.Tests;

public sealed class ApiIntegrationTests
{
    private sealed class TestUserContext
    {
        public bool IsAuthenticated { get; set; }
        public Guid UserId { get; set; } = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        public string DisplayName { get; set; } = "Test Host";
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
                new Claim("sub", "test-subject"),
                new Claim(MusicallyClaimTypes.UserId, userContext.UserId.ToString("D")),
                new Claim(MusicallyClaimTypes.DisplayName, userContext.DisplayName),
                new Claim(MusicallyClaimTypes.IsAdmin, userContext.IsAdmin ? "true" : "false")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme)));
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environmentName = "Development",
        TestUserContext? testUser = null,
        Dictionary<string, string?>? extraConfig = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                Dictionary<string, string?> settings = new()
                {
                    ["DBConnectionString"] = null,
                    ["Cors:AllowedOrigins:0"] = "https://musically.test"
                };

                if (extraConfig is not null)
                {
                    foreach ((string key, string? value) in extraConfig)
                    {
                        settings[key] = value;
                    }
                }

                configBuilder.AddInMemoryCollection(settings);
            });

            if (testUser is not null)
            {
                const string testScheme = "TestCookie";
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(testUser);
                    services.AddAuthentication(options =>
                        {
                            options.DefaultScheme = testScheme;
                            options.DefaultAuthenticateScheme = testScheme;
                            options.DefaultChallengeScheme = testScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(
                            testScheme,
                            _ => { });
                });
            }
        });
    }

    [Fact]
    public async Task Health_OutsideDevelopmentWithoutDb_Returns503()
    {
        await using WebApplicationFactory<Program> factory = CreateFactory(environmentName: "Production");
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Login_RejectsExternalAndProtocolRelativeReturnUrls()
    {
        await using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        HttpResponseMessage protocolRelative = await client.GetAsync("/api/auth/login?returnUrl=//evil.com");
        HttpResponseMessage externalAbsolute = await client.GetAsync("/api/auth/login?returnUrl=https://evil.com");

        Assert.Equal(HttpStatusCode.BadRequest, protocolRelative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, externalAbsolute.StatusCode);
    }

    [Fact]
    public async Task AuthMeAndProfileMe_HandleAnonymousAndAuthenticatedCallers()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: userContext);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        JsonDocument anonMe = await client.GetFromJsonAsync<JsonDocument>("/api/auth/me")
            ?? throw new InvalidOperationException("Missing JSON payload.");
        Assert.False(anonMe.RootElement.GetProperty("authenticated").GetBoolean());

        HttpResponseMessage profileUnauth = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.Unauthorized, profileUnauth.StatusCode);

        userContext.IsAuthenticated = true;
        userContext.IsAdmin = true;
        JsonDocument authedMe = await client.GetFromJsonAsync<JsonDocument>("/api/auth/me")
            ?? throw new InvalidOperationException("Missing JSON payload.");
        Assert.True(authedMe.RootElement.GetProperty("authenticated").GetBoolean());
        Assert.True(authedMe.RootElement.GetProperty("isAdmin").GetBoolean());
        Assert.Equal("Test Host", authedMe.RootElement.GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Logout_EnforcesCsrfHeaders()
    {
        TestUserContext userContext = new() { IsAuthenticated = true };
        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: userContext);
        using HttpClient client = factory.CreateClient();

        using HttpRequestMessage missingHeader = new(HttpMethod.Post, "/api/auth/logout");
        missingHeader.Headers.Add("Origin", "https://musically.test");
        HttpResponseMessage noHeaderResp = await client.SendAsync(missingHeader);
        Assert.Equal(HttpStatusCode.Forbidden, noHeaderResp.StatusCode);

        using HttpRequestMessage badOrigin = new(HttpMethod.Post, "/api/auth/logout");
        badOrigin.Headers.Add("Origin", "https://evil.com");
        badOrigin.Headers.Add("X-Requested-With", "fetch");
        HttpResponseMessage badOriginResp = await client.SendAsync(badOrigin);
        Assert.Equal(HttpStatusCode.Forbidden, badOriginResp.StatusCode);

        using HttpRequestMessage valid = new(HttpMethod.Post, "/api/auth/logout");
        valid.Headers.Add("Origin", "https://musically.test");
        valid.Headers.Add("X-Requested-With", "fetch");
        HttpResponseMessage validResp = await client.SendAsync(valid);
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);
    }

    [Fact]
    public async Task WebSocketOriginGuard_BlocksMissingOrUntrustedOrigin()
    {
        await using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        using HttpRequestMessage missingOriginWs = new(HttpMethod.Get, "/hubs/game");
        missingOriginWs.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        missingOriginWs.Headers.TryAddWithoutValidation("Upgrade", "websocket");
        HttpResponseMessage missingResp = await client.SendAsync(missingOriginWs);
        Assert.Equal(HttpStatusCode.Forbidden, missingResp.StatusCode);

        using HttpRequestMessage evilOriginWs = new(HttpMethod.Get, "/hubs/game");
        evilOriginWs.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        evilOriginWs.Headers.TryAddWithoutValidation("Upgrade", "websocket");
        evilOriginWs.Headers.Add("Origin", "https://evil.example");
        HttpResponseMessage evilResp = await client.SendAsync(evilOriginWs);
        Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);
    }

    [Fact]
    public async Task GameHub_AllowsGuestPlayerJoinAndBlocksAnonymousHostCalls()
    {
        TestUserContext hostContext = new() { IsAuthenticated = true };
        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: hostContext);

        // 1. Authenticated host creates room and listens for RoomRosterUpdated
        TaskCompletionSource<(int Count, IReadOnlyList<PlayerSummaryDto> TopPlayers)> rosterTcs = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using HubConnection hostConnection = new HubConnectionBuilder()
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

        hostConnection.On<int, IReadOnlyList<PlayerSummaryDto>>("RoomRosterUpdated", (count, top) =>
        {
            rosterTcs.TrySetResult((count, top));
        });

        await hostConnection.StartAsync();
        CreateRoomResultDto room = await hostConnection.InvokeAsync<CreateRoomResultDto>("CreateRoom", "Tanner", 10, "local", null);
        Assert.False(string.IsNullOrWhiteSpace(room.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(room.HostToken));

        // 2. Disconnect authenticated host state -> simulate anonymous guest on a second connection
        hostContext.IsAuthenticated = false;
        TaskCompletionSource<RoomSyncSnapshotDto> guestSyncTcs = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using HubConnection guestConnection = new HubConnectionBuilder()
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

        guestConnection.On<RoomSyncSnapshotDto>("FullStateSync", snapshot =>
        {
            guestSyncTcs.TrySetResult(snapshot);
        });

        await guestConnection.StartAsync();

        // Anonymous guest MUST NOT be allowed to invoke Host methods
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync<CreateRoomResultDto>("CreateRoom", "Intruder", 10, "local", null));
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken));

        // Anonymous guest CAN join the room cleanly (even with uppercase UUIDv4 -> normalized to lowercase)
        string guestSessionId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        await guestConnection.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionId, "Guest Golfer");
        await guestConnection.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionId.ToLowerInvariant(), "Guest Golfer Updated");

        RoomSyncSnapshotDto snapshot = await guestSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(room.RoomCode, snapshot.RoomCode);
        Assert.Null(snapshot.HostPlaybackUri);
        Assert.Single(snapshot.TopPlayers);
        Assert.NotEqual(Guid.Parse(guestSessionId), snapshot.TopPlayers[0].PlayerId);

        (int activeCount, IReadOnlyList<PlayerSummaryDto> roster) = await rosterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, activeCount);
        Assert.Single(roster);

        // Anonymous caller cannot call JoinRoomAsHost or RecoverHostToken either
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken));
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync<CreateRoomResultDto>("RecoverHostToken", room.RoomCode));

        // Authenticated host can JoinRoomAsHost and RecoverHostToken (rotating token)
        await hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken);
        CreateRoomResultDto recovered = await hostConnection.InvokeAsync<CreateRoomResultDto>("RecoverHostToken", room.RoomCode);
        Assert.Equal(room.RoomCode, recovered.RoomCode);
        Assert.NotEqual(room.HostToken, recovered.HostToken);
        await hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, recovered.HostToken);
        await Assert.ThrowsAsync<HubException>(() =>
            hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken));
    }

    [Fact]
    public async Task LogtoConfigured_ApiReturns401Json_LoginChallengesOidc_AndLogoutReturnsEndSessionUrl()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };

        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Staging");
                builder.UseSetting("Cors:AllowedOrigins:0", "https://musically.test");
                builder.UseSetting("Logto:Authority", "https://auth.musically.test/oidc");
                builder.UseSetting("Logto:ClientId", "musically-bff-test");
                builder.UseSetting("Logto:ClientSecret", "test-secret-value");

                builder.ConfigureServices(services =>
                {
                    services.PostConfigure<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(
                        Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectDefaults.AuthenticationScheme,
                        options =>
                        {
                            Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration oidcConfig = new()
                            {
                                Issuer = "https://auth.musically.test/oidc",
                                AuthorizationEndpoint = "https://auth.musically.test/oidc/auth",
                                TokenEndpoint = "https://auth.musically.test/oidc/token",
                                EndSessionEndpoint = "https://auth.musically.test/oidc/session/end"
                            };
                            options.Configuration = oidcConfig;
                            options.ConfigurationManager =
                                new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>(
                                    oidcConfig);
                        });

                    services.AddSingleton(userContext);
                    const string testScheme = "TestCookie";
                    services.AddAuthentication(options =>
                        {
                            options.DefaultScheme = testScheme;
                            options.DefaultAuthenticateScheme = testScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(testScheme, _ => { });
                });
            });

        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://musically.test")
        });

        // 1. Unauthenticated /api/profile/me MUST return 401 JSON (never 302 to Logto)
        HttpResponseMessage unauthProfile = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthProfile.StatusCode);

        // 2. Unauthenticated POST /api/auth/logout MUST also return 401 JSON
        using HttpRequestMessage unauthLogout = new(HttpMethod.Post, "/api/auth/logout");
        unauthLogout.Headers.Add("Origin", "https://musically.test");
        unauthLogout.Headers.Add("X-Requested-With", "fetch");
        HttpResponseMessage unauthLogoutResp = await client.SendAsync(unauthLogout);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthLogoutResp.StatusCode);

        // 3. Interactive GET /api/auth/login?returnUrl=/host challenges OpenIdConnect -> 302 query mode to Logto
        HttpResponseMessage loginResp = await client.GetAsync("/api/auth/login?returnUrl=/host");
        Assert.Equal(HttpStatusCode.Redirect, loginResp.StatusCode);
        Assert.NotNull(loginResp.Headers.Location);
        string redirectUrl = loginResp.Headers.Location.ToString();
        Assert.StartsWith("https://auth.musically.test/oidc/auth?", redirectUrl, StringComparison.Ordinal);
        Assert.Contains("response_type=code", redirectUrl, StringComparison.Ordinal);
        Assert.Contains("code_challenge=", redirectUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("response_mode=form_post", redirectUrl, StringComparison.OrdinalIgnoreCase);

        // 4. UseApiCsrfGuard must NOT reject /api/auth/callback with 403 even on cross-site POST
        using HttpRequestMessage oidcPostCallback = new(HttpMethod.Post, "/api/auth/callback");
        oidcPostCallback.Headers.Add("Origin", "https://auth.musically.test");
        HttpResponseMessage callbackResp = await client.SendAsync(oidcPostCallback);
        Assert.NotEqual(HttpStatusCode.Forbidden, callbackResp.StatusCode);

        // 5. Authenticated /api/profile/me without DB returns 503 database_unavailable
        userContext.IsAuthenticated = true;
        HttpResponseMessage authedProfileNoDb = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, authedProfileNoDb.StatusCode);

        // 6. Authenticated POST /api/auth/logout clears cookie and returns Logto endSessionUrl
        using HttpRequestMessage authLogout = new(HttpMethod.Post, "/api/auth/logout");
        authLogout.Headers.Add("Origin", "https://musically.test");
        authLogout.Headers.Add("X-Requested-With", "fetch");
        HttpResponseMessage authLogoutResp = await client.SendAsync(authLogout);
        Assert.Equal(HttpStatusCode.OK, authLogoutResp.StatusCode);

        using JsonDocument payload = JsonDocument.Parse(await authLogoutResp.Content.ReadAsStringAsync());
        Assert.True(payload.RootElement.GetProperty("loggedOut").GetBoolean());
        string? endSessionUrl = payload.RootElement.GetProperty("endSessionUrl").GetString();
        Assert.NotNull(endSessionUrl);
        Assert.StartsWith("https://auth.musically.test/oidc/session/end?", endSessionUrl, StringComparison.Ordinal);
        Assert.Contains("client_id=musically-bff-test", endSessionUrl, StringComparison.Ordinal);
    }
}
