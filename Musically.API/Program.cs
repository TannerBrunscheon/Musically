using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Musically.API.Auth;
using Musically.API.DependencyInjection;
using Musically.API.Game.Grains;
using Musically.API.Hubs;
using Orleans.Configuration;
using Musically.API.Security;
using Npgsql;
using OpenTelemetry.Trace;
using PostgreSignalR;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

if (!builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole();
}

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
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 2;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddMusicallyPersistence(builder.Configuration, out NpgsqlDataSource dataSource);
builder.Services.AddMusicallyMusicProviders(builder.Configuration);
builder.Services.AddMusicallyGameEngine();

builder.UseOrleans(silo =>
{
    int? siloPort = builder.Configuration.GetValue<int?>("Orleans:SiloPort");
    int? gatewayPort = builder.Configuration.GetValue<int?>("Orleans:GatewayPort");
    string clusterId = builder.Configuration["Orleans:ClusterId"] ?? "musically-local";
    string serviceId = builder.Configuration["Orleans:ServiceId"] ?? "musically-api";

    if (siloPort.HasValue && gatewayPort.HasValue)
    {
        silo.UseLocalhostClustering(
            siloPort.Value,
            gatewayPort.Value,
            serviceId: serviceId,
            clusterId: clusterId);
    }
    else
    {
        silo.UseLocalhostClustering(serviceId: serviceId, clusterId: clusterId);
    }

    silo.Configure<GrainCollectionOptions>(options =>
        options.CollectionAge = TimeSpan.FromMinutes(2));
    silo.AddStartupTask<OrleansStartupRecoveryTask>();
});

IDataProtectionBuilder dataProtection = builder.Services
    .AddDataProtection()
    .SetApplicationName("Musically");
dataProtection.PersistKeysToPostgres(builder.Services);

ISignalRServerBuilder signalRBuilder = builder.Services.AddSignalR()
    .AddHubOptions<GameHub>(options => options.AddFilter<GameHubExceptionFilter>());
bool usePostgresBackplane = builder.Configuration.GetValue("SignalR:UsePostgresBackplane", defaultValue: false);
if (usePostgresBackplane)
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
                message = "Too many requests. Please wait a minute before trying again."
            },
            cancellationToken);
    };

    options.AddPolicy("health", httpContext =>
    {
        string partitionKey = $"health-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.AddPolicy("auth", httpContext =>
    {
        string partitionKey = $"auth-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.AddPolicy("auth-me", httpContext =>
    {
        string partitionKey = $"auth-me-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 240,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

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

    options.AddPolicy("league-lookup", httpContext =>
    {
        string? userId = httpContext.User.FindFirstValue(MusicallyClaimTypes.UserId);
        string partitionKey = !string.IsNullOrWhiteSpace(userId)
            ? $"league-lookup:{userId}"
            : $"league-lookup-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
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

if (usePostgresBackplane)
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
