using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Lifecycle;

namespace Musically.API.Game.Hosting;

/// <summary>
/// Evaluates SongSummary / RoundSummary hold timers and dispatches auto-advance transitions safely.
/// </summary>
public sealed class SummaryAutoAdvanceService(
    GameFlowService flowService,
    RoomLifecycleService lifecycleService,
    TimeProvider timeProvider,
    ILogger<SummaryAutoAdvanceService>? logger = null)
{
    private readonly ILogger<SummaryAutoAdvanceService> _logger = logger ?? NullLogger<SummaryAutoAdvanceService>.Instance;

    public async Task ProcessSummaryTickSafeAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        SummaryTickOutcome outcome;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            outcome = SummaryTickDecisions.EvaluateSummaryTick(state, now, _logger);
            roomLock.Release(); // Hot-path invariant: release per-room lock before async auto-advance or finish dispatch.
        }

        if (outcome is DeferSummaryAction)
        {
            return;
        }

        bool resetOnErrorOrAbort = false;
        try
        {
            await (outcome switch
            {
                DeferSummaryAction => Task.CompletedTask,
                FinishGameSummaryAction finish => lifecycleService.FinishGameCoreAsync(
                    state.RoomCode,
                    finish.HostUserId,
                    hostToken: null,
                    allowAutoAdvance: true,
                    cancellationToken),
                AdvanceRoundSummaryAction advance => flowService.StartNextRoundAutoAdvanceAsync(
                    state.RoomCode,
                    advance.HostUserId,
                    cancellationToken)
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            resetOnErrorOrAbort = true;
            throw;
        }
        catch (Exception ex)
        {
            resetOnErrorOrAbort = true;
            _logger.LogError(ex, "Auto-advance failed for room {RoomCode}; backing off before retry.", state.RoomCode);
        }
        finally
        {
            if (resetOnErrorOrAbort)
            {
                await using RoomLockHandle resetLock = await state.AcquireLockAsync(CancellationToken.None);
                SummaryTickDecisions.ResetAutoAdvanceAfterFailure(state, timeProvider.GetUtcNow());
            }
        }
    }
}
