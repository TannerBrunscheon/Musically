using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Integration;

public abstract class ApiIntegrationTestBase
{
    protected sealed class TestUserContext
    {
        public bool IsAuthenticated { get; set; }
        public Guid UserId { get; set; } = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        public string DisplayName { get; set; } = "Test Host";
        public bool IsAdmin { get; set; }
    }

    protected sealed class TestCookieAuthHandler(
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

    protected static WebApplicationFactory<Program> CreateFactory(
        string environmentName = "Development",
        TestUserContext? testUser = null,
        Dictionary<string, string?>? extraConfig = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "MUSICALLY_TEST_DB must be set to run API integration tests (PostgreSQL is the sole persistence backend).");
            }

            // DBConnectionString is read during Program host-build, so it must be set via UseSetting.
            TestMigrationRunner.EnsureSchemaInitialized(connectionString);
            builder.UseSetting("DBConnectionString", connectionString);
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                (int siloPort, int gatewayPort) = EngineTestHarness.AllocateOrleansPortPair();
                Dictionary<string, string?> settings = new()
                {
                    ["Cors:AllowedOrigins:0"] = "https://musically.test",
                    ["Orleans:SiloPort"] = siloPort.ToString(),
                    ["Orleans:GatewayPort"] = gatewayPort.ToString(),
                    ["Orleans:ClusterId"] = $"int-{Guid.NewGuid():N}",
                    ["Orleans:ServiceId"] = "musically-int"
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

    protected static HttpRequestMessage CreateCsrfJsonRequest(HttpMethod method, string path, object body)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("Origin", "https://musically.test");
        request.Headers.Add("X-Requested-With", "fetch");
        return request;
    }

    protected static HubConnection CreateHubConnection(WebApplicationFactory<Program> factory)
    {
        TestUserContext? testUser = factory.Services.GetService<TestUserContext>();
        if (testUser is { IsAuthenticated: true })
        {
            Npgsql.NpgsqlDataSource dataSource = factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>();
            using Npgsql.NpgsqlConnection conn = dataSource.OpenConnection();
            using Npgsql.NpgsqlCommand cmd = new(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, @Sub, @Email, @DisplayName)
                ON CONFLICT (user_id) DO NOTHING;
                """,
                conn);
            cmd.Parameters.AddWithValue("UserId", testUser.UserId);
            cmd.Parameters.AddWithValue("Sub", $"test-subj-{testUser.UserId:N}");
            cmd.Parameters.AddWithValue("Email", $"test-{testUser.UserId:N}@musically.test");
            cmd.Parameters.AddWithValue("DisplayName", $"Host_{testUser.UserId:N}"[..16]);
            cmd.ExecuteNonQuery();
        }

        return new HubConnectionBuilder()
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
}
