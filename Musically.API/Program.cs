using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Musically.API.Auth;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Guessing;
using Musically.API.Game.Hosting;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Playback;
using Musically.API.Game.Queue;
using Musically.API.Game.Recovery;
using Musically.API.Game.Stage;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Npgsql;
using OpenTelemetry.Trace;
using PostgreSignalR;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Reads OTEL_EXPORTER_OTLP_* and OTEL_SERVICE_NAME from Railway environment; exports traces only.
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddNpgsql()
        .AddOtlpExporter());

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 2;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

NpgsqlDataSource? dataSource = null;
string? connectionString = builder.Configuration["DBConnectionString"];
if (!string.IsNullOrWhiteSpace(connectionString))
{
    NpgsqlConnectionStringBuilder csBuilder = new(connectionString);
    if (!connectionString.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase) &&
        !connectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase))
    {
        // Cap default pool below Postgres max_connections=100 so 1,000+ join bursts never exhaust DB slots.
        csBuilder.MaxPoolSize = 50;
    }

    dataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
    // Register via factory so ServiceProvider disposes dataSource cleanly after hosted services stop.
    builder.Services.AddSingleton<NpgsqlDataSource>(_ => dataSource);
    builder.Services.AddScoped<IUserSyncService, UserSyncService>();
    builder.Services.AddSingleton<IRoomCreationStore, PostgresRoomCreationStore>();
    builder.Services.AddSingleton<IRoomMembershipStore, PostgresRoomMembershipStore>();
    builder.Services.AddSingleton<IRoomRosterReader, PostgresRoomRosterReader>();
    builder.Services.AddSingleton<IRoundStore, PostgresRoundStore>();
    builder.Services.AddSingleton<IPlaybackStateStore, PostgresPlaybackStateStore>();
    builder.Services.AddSingleton<IRoomLifecycleStore, PostgresRoomLifecycleStore>();
    builder.Services.AddSingleton<IModerationStore, PostgresModerationStore>();
    builder.Services.AddSingleton<IPlayerPresenceStore, PostgresPlayerPresenceStore>();
    builder.Services.AddSingleton<IRoomRecoveryStore, PostgresRoomRecoveryStore>();
    builder.Services.AddSingleton<IMusicConnectionStore, PostgresMusicConnectionStore>();
    builder.Services.AddSingleton<ITrackCatalogService, PostgresTrackCatalogService>();
    builder.Services.AddSingleton<RoundPersistenceHostedService>();
    builder.Services.AddSingleton<ISolveEventSink>(sp => sp.GetRequiredService<RoundPersistenceHostedService>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<RoundPersistenceHostedService>());
}
else
{
    builder.Services.AddSingleton<InMemoryRoomDatabase>();
    builder.Services.AddSingleton<IRoomCreationStore, InMemoryRoomCreationStore>();
    builder.Services.AddSingleton<IRoomMembershipStore, InMemoryRoomMembershipStore>();
    builder.Services.AddSingleton<IRoomRosterReader, InMemoryRoomRosterReader>();
    builder.Services.AddSingleton<IRoundStore, InMemoryRoundStore>();
    builder.Services.AddSingleton<IPlaybackStateStore, InMemoryPlaybackStateStore>();
    builder.Services.AddSingleton<IRoomLifecycleStore, InMemoryRoomLifecycleStore>();
    builder.Services.AddSingleton<IModerationStore, InMemoryModerationStore>();
    builder.Services.AddSingleton<IPlayerPresenceStore, InMemoryPlayerPresenceStore>();
    builder.Services.AddSingleton<IRoomRecoveryStore, InMemoryRoomRecoveryStore>();
    builder.Services.AddSingleton<IMusicConnectionStore, InMemoryMusicConnectionStore>();
    builder.Services.AddSingleton<ITrackCatalogService, InMemoryTrackCatalogService>();
    builder.Services.AddSingleton<ISolveEventSink, NoOpSolveEventSink>();
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SpotifyOptions>(builder.Configuration.GetSection(SpotifyOptions.SectionName));
builder.Services.AddHttpClient(SpotifyMusicProvider.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<LocalDemoMusicProvider>();
builder.Services.AddSingleton<SpotifyMusicProvider>();
builder.Services.AddSingleton<IMusicProvider>(sp => sp.GetRequiredService<LocalDemoMusicProvider>());
builder.Services.AddSingleton<IMusicProvider>(sp => sp.GetRequiredService<SpotifyMusicProvider>());
builder.Services.AddSingleton<IMusicProviderRegistry, MusicProviderRegistry>();
builder.Services.AddHostedService<LocalDemoTrackSeeder>();

builder.Services.AddSingleton<RoomRegistry>();
builder.Services.AddSingleton<RoomBroadcaster>();
builder.Services.AddSingleton<RoomLifecycleService>();
builder.Services.AddSingleton<StageDisplayService>();
builder.Services.AddSingleton<RoomOptionsService>();
builder.Services.AddSingleton<RoomModerationService>();
builder.Services.AddSingleton<RoundQueueService>();
builder.Services.AddSingleton<GameFlowService>();
builder.Services.AddSingleton<PlaybackCoordinator>();
builder.Services.AddSingleton<GuessEvaluationService>();
builder.Services.AddSingleton<SummaryAutoAdvanceService>();
builder.Services.AddSingleton<RoomTickProcessor>();
builder.Services.AddSingleton<RoomRecoveryService>();
builder.Services.AddSingleton<GameHubExceptionFilter>();
builder.Services.AddHostedService<RoomTickHostedService>();

IDataProtectionBuilder dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("Musically");
if (dataSource is not null)
{
    dataProtection.PersistKeysToPostgres(builder.Services);
}

ISignalRServerBuilder signalRBuilder = builder.Services.AddSignalR()
    .AddHubOptions<GameHub>(options => options.AddFilter<GameHubExceptionFilter>());
if (dataSource is not null)
{
    signalRBuilder
        .AddPostgresBackplane(dataSource, options =>
        {
            options.Prefix = "musictrivia";
            options.ChannelRouting = ChannelRouting.Shared;
        })
        .AddBackplaneTablePayloadStrategy(options =>
        {
            options.AutomaticCleanup = true;
            options.AutomaticCleanupTtlMs = 5000;
            options.AutomaticCleanupIntervalMs = 60000;
        });
}

builder.Services.AddMusicallyAuth(builder.Configuration, builder.Environment);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new
            {
                error = "rate_limit_exceeded",
                message = "Too many guest-claim attempts. Please wait a minute before trying again."
            },
            cancellationToken);
    };

    options.AddPolicy("claim-guest", httpContext =>
    {
        string? userId = httpContext.User.FindFirstValue(MusicallyClaimTypes.UserId);
        string partitionKey = !string.IsNullOrWhiteSpace(userId)
            ? $"user:{userId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

builder.Services.AddCors();
builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        string[] origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        options.AddDefaultPolicy(policy =>
        {
            if (origins.Length > 0)
            {
                policy.WithOrigins(origins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            }
        });
    });

WebApplication app = builder.Build();

if (dataSource is not null)
{
    await app.InitializePostgresBackplanePayloadTableAsync();
}

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

string[] allowedOrigins = app.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
app.UseCors();
app.UseWebSocketOriginGuard(allowedOrigins);
app.UseApiCsrfGuard(allowedOrigins);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<GameHub>("/hubs/game");

app.Run();

public partial class Program;
