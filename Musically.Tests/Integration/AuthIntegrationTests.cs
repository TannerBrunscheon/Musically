using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Musically.Tests.Integration;

public sealed class AuthIntegrationTests : ApiIntegrationTestBase
{
    [Fact]
    public async Task Health_WithConfiguredDb_Returns200()
    {
        await using WebApplicationFactory<Program> factory = CreateFactory(environmentName: "Production");
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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
        TestUserContext userContext = new() { IsAuthenticated = false, UserId = Guid.NewGuid() };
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
    public async Task LogtoConfigured_ApiReturns401Json_LoginChallengesOidc_AndLogoutReturnsEndSessionUrl()
    {
        TestUserContext userContext = new() { IsAuthenticated = false, UserId = Guid.NewGuid() };

        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Staging");
                string connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB")
                    ?? throw new InvalidOperationException("MUSICALLY_TEST_DB must be set.");
                Musically.Tests.Infrastructure.TestMigrationRunner.EnsureSchemaInitialized(connectionString);
                builder.UseSetting("DBConnectionString", connectionString);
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
                                PushedAuthorizationRequestEndpoint = "https://auth.musically.test/oidc/request",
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

        // 5. Authenticated /api/profile/me for an unsynced user returns 404 (no-DB 503 mode retired in #166).
        userContext.IsAuthenticated = true;
        HttpResponseMessage authedProfileResp = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.NotFound, authedProfileResp.StatusCode);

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
