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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Characterization;

public static class CharacterizationHubFixture
{
    public const string UserIdHeader = "X-Characterization-User-Id";
    public const string DisplayNameHeader = "X-Characterization-Display-Name";
    public const string IsAdminHeader = "X-Characterization-Is-Admin";

    private sealed class HeaderTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? rawUserId = Request.Headers[UserIdHeader].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(rawUserId) || !Guid.TryParse(rawUserId, out Guid userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            string displayName = Request.Headers[DisplayNameHeader].FirstOrDefault() ?? "Test User";
            bool isAdmin = string.Equals(Request.Headers[IsAdminHeader].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase);

            ClaimsIdentity identity = new(
            [
                new Claim("sub", $"char-{userId:N}"),
                new Claim(MusicallyClaimTypes.UserId, userId.ToString("D")),
                new Claim(MusicallyClaimTypes.DisplayName, displayName),
                new Claim(MusicallyClaimTypes.IsAdmin, isAdmin ? "true" : "false")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), CookieAuthenticationDefaults.AuthenticationScheme)));
        }
    }

    public static WebApplicationFactory<Program> CreateFactory(
        ManualTimeProvider? timeProvider = null,
        string? dbConnectionString = null,
        string? replicaId = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");

            // DBConnectionString is read during Program host-build, so it must be set via UseSetting
            // (host configuration) rather than ConfigureAppConfiguration, which is applied too late.
            string? resolvedConnectionString = !string.IsNullOrWhiteSpace(dbConnectionString)
                ? dbConnectionString
                : Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
            if (!string.IsNullOrWhiteSpace(resolvedConnectionString))
            {
                TestMigrationRunner.EnsureSchemaInitialized(resolvedConnectionString);
                builder.UseSetting("DBConnectionString", resolvedConnectionString);
            }

            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                (int siloPort, int gatewayPort) = EngineTestHarness.AllocateOrleansPortPair();
                Dictionary<string, string?> settings = new()
                {
                    ["Cors:AllowedOrigins:0"] = "https://musically.test",
                    ["Orleans:SiloPort"] = siloPort.ToString(),
                    ["Orleans:GatewayPort"] = gatewayPort.ToString(),
                    ["Orleans:ClusterId"] = $"char-{Guid.NewGuid():N}",
                    ["Orleans:ServiceId"] = "musically-char"
                };

                if (!string.IsNullOrWhiteSpace(replicaId))
                {
                    settings["RAILWAY_REPLICA_ID"] = replicaId;
                }

                configBuilder.AddInMemoryCollection(settings);
            });

            builder.ConfigureServices(services =>
            {
                if (timeProvider is not null)
                {
                    services.RemoveAll<GameTimeProvider>();
                    services.AddSingleton(new GameTimeProvider(timeProvider));
                }

                const string testScheme = "CharacterizationCookie";
                services.AddAuthentication(options =>
                    {
                        options.DefaultScheme = testScheme;
                        options.DefaultAuthenticateScheme = testScheme;
                        options.DefaultChallengeScheme = testScheme;
                    })
                    .AddScheme<AuthenticationSchemeOptions, HeaderTestAuthHandler>(
                        testScheme,
                        _ => { });
            });
        });
    }

    public static async Task<(HubConnection Connection, RecordingHubClient Events)> ConnectAsync(
        WebApplicationFactory<Program> factory,
        Guid? userId = null,
        string? displayName = null,
        bool isAdmin = false)
    {
        if (userId.HasValue)
        {
            Npgsql.NpgsqlDataSource dataSource = factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>();
            await using Npgsql.NpgsqlConnection conn = await dataSource.OpenConnectionAsync();
            await using Npgsql.NpgsqlCommand cmd = new(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, @Sub, @Email, @DisplayName)
                ON CONFLICT (user_id) DO NOTHING;
                """,
                conn);
            cmd.Parameters.AddWithValue("UserId", userId.Value);
            cmd.Parameters.AddWithValue("Sub", $"char-{userId.Value:N}");
            cmd.Parameters.AddWithValue("Email", $"char-{userId.Value:N}@musically.test");
            cmd.Parameters.AddWithValue("DisplayName", $"Char_{userId.Value:N}"[..16]);
            await cmd.ExecuteNonQueryAsync();
        }

        HubConnection connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/game"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = async (wsContext, ct) =>
                {
                    Microsoft.AspNetCore.TestHost.WebSocketClient wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req =>
                    {
                        req.Headers.Origin = "https://musically.test";
                        if (userId.HasValue)
                        {
                            req.Headers[UserIdHeader] = userId.Value.ToString("D");
                            req.Headers[DisplayNameHeader] = displayName ?? "Host";
                            req.Headers[IsAdminHeader] = isAdmin ? "true" : "false";
                        }
                    };
                    return await wsClient.ConnectAsync(wsContext.Uri, ct);
                };
            })
            .Build();

        RecordingHubClient events = new();
        events.Attach(connection);
        await connection.StartAsync();
        return (connection, events);
    }
}
