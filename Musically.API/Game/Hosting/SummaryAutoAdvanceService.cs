using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;

namespace Musically.API.Game.Hosting;

/// <summary>
/// [Layer 3] Executes external auto-advance round start transitions returned by <see cref="IRoomGrain.RunTickStepAsync"/>
/// with failure backoff outside the grain turn loop.
/// </summary>
public sealed class SummaryAutoAdvanceService(
    GameFlowService flowService,
    IGrainFactory grains,
    ILogger<SummaryAutoAdvanceService>? logger = null)
{
    private readonly ILogger<SummaryAutoAdvanceService> _logger = logger ?? NullLogger<SummaryAutoAdvanceService>.Instance;

    internal async Task ExecutePreparedAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        StartRoundPreparation prep,
        CancellationToken cancellationToken)
    {
        bool resetOnErrorOrAbort = false;
        try
        {
            await flowService.ExecutePreparedAutoAdvanceAsync(roomCode, hostUserId, prep, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            resetOnErrorOrAbort = true;
            throw;
        }
        catch (Exception ex)
        {
            resetOnErrorOrAbort = true;
            _logger.LogError(ex, "Auto-advance failed for room {RoomCode}; backing off before retry.", roomCode);
        }
        finally
        {
            if (resetOnErrorOrAbort)
            {
                await grains.GetGrain<IRoomGrain>(roomCode).ResetAutoAdvanceAfterFailureAsync();
            }
        }
    }
}
