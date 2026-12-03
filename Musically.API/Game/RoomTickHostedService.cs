using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Musically.API.Game;

/// <summary>
/// Background hosted service executing the 250ms in-memory room tick loop and ~2s heartbeat/recovery sweep
/// on independent concurrent loops so database heartbeat/recovery latency never stalls reveal ticks.
/// </summary>
public sealed class RoomTickHostedService : BackgroundService
{
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan DefaultHeartbeatInterval = TimeSpan.FromSeconds(2);

    private readonly RoomEngineService _engine;
    private readonly ILogger<RoomTickHostedService> _logger;
    private readonly TimeSpan _tickInterval;
    private readonly TimeSpan _heartbeatInterval;

    [ActivatorUtilitiesConstructor]
    public RoomTickHostedService(
        RoomEngineService engine,
        ILogger<RoomTickHostedService>? logger = null,
        TimeProvider? timeProvider = null)
        : this(engine, logger, timeProvider, DefaultTickInterval, DefaultHeartbeatInterval)
    {
    }

    public RoomTickHostedService(
        RoomEngineService engine,
        ILogger<RoomTickHostedService>? logger,
        TimeProvider? timeProvider,
        TimeSpan tickInterval,
        TimeSpan heartbeatInterval)
    {
        if (tickInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(tickInterval), "Tick interval must be positive.");
        }

        if (heartbeatInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(heartbeatInterval), "Heartbeat interval must be positive.");
        }

        _ = timeProvider;
        _engine = engine;
        _logger = logger ?? NullLogger<RoomTickHostedService>.Instance;
        _tickInterval = tickInterval;
        _heartbeatInterval = heartbeatInterval;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(
            RunTickLoopAsync(stoppingToken),
            RunHeartbeatLoopAsync(stoppingToken));

    private async Task RunTickLoopAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_tickInterval);
        try
        {
            do
            {
                await RunTickSafeAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_heartbeatInterval);
        try
        {
            do
            {
                await RunHeartbeatAndRecoverySafeAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    private async Task RunTickSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _engine.ProcessTickAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception during 250ms room engine tick.");
        }
    }

    private async Task RunHeartbeatAndRecoverySafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _engine.ProcessHeartbeatAndRecoveryAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception during room heartbeat/recovery sweep.");
        }
    }
}
