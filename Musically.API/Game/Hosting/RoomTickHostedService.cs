using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Hosting;
using Musically.API.Game.Recovery;

namespace Musically.API.Game.Hosting;

/// <summary>
/// Background hosted service executing the 250ms in-memory room tick loop and ~2s heartbeat/recovery sweep
/// on independent non-overlapping concurrent loops so database heartbeat/recovery latency never stalls reveal ticks.
/// </summary>
public sealed class RoomTickHostedService : BackgroundService
{
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan DefaultHeartbeatInterval = TimeSpan.FromSeconds(2);

    private readonly RoomTickProcessor _tickProcessor;
    private readonly RoomRecoveryService _recoveryService;
    private readonly ILogger<RoomTickHostedService> _logger;
    private readonly TimeSpan _tickInterval;
    private readonly TimeSpan _heartbeatInterval;
    private readonly bool _enableGlobalTickLoop;

    private int _tickInFlight;
    private int _heartbeatInFlight;

    [ActivatorUtilitiesConstructor]
    public RoomTickHostedService(
        RoomTickProcessor tickProcessor,
        RoomRecoveryService recoveryService,
        ILogger<RoomTickHostedService>? logger = null,
        TimeProvider? timeProvider = null)
        : this(
            tickProcessor,
            recoveryService,
            logger,
            timeProvider,
            DefaultTickInterval,
            DefaultHeartbeatInterval,
            enableGlobalTickLoop: false)
    {
    }

    public RoomTickHostedService(
        RoomTickProcessor tickProcessor,
        RoomRecoveryService recoveryService,
        ILogger<RoomTickHostedService>? logger,
        TimeProvider? timeProvider,
        TimeSpan tickInterval,
        TimeSpan heartbeatInterval,
        bool enableGlobalTickLoop = true)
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
        _tickProcessor = tickProcessor;
        _recoveryService = recoveryService;
        _logger = logger ?? NullLogger<RoomTickHostedService>.Instance;
        _tickInterval = tickInterval;
        _heartbeatInterval = heartbeatInterval;
        _enableGlobalTickLoop = enableGlobalTickLoop;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        _enableGlobalTickLoop
            ? Task.WhenAll(RunTickLoopAsync(stoppingToken), RunHeartbeatLoopAsync(stoppingToken))
            : RunHeartbeatLoopAsync(stoppingToken);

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
        if (Interlocked.CompareExchange(ref _tickInFlight, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await _tickProcessor.ProcessTickAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception during 250ms room engine tick.");
        }
        finally
        {
            Volatile.Write(ref _tickInFlight, 0);
        }
    }

    private async Task RunHeartbeatAndRecoverySafeAsync(CancellationToken stoppingToken)
    {
        if (Interlocked.CompareExchange(ref _heartbeatInFlight, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await _recoveryService.ProcessHeartbeatAndRecoveryAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception during room heartbeat/recovery sweep.");
        }
        finally
        {
            Volatile.Write(ref _heartbeatInFlight, 0);
        }
    }
}
