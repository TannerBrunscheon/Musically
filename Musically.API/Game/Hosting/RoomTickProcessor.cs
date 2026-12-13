using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Playback;

namespace Musically.API.Game.Hosting;

/// <summary>
/// Executes one 250ms tick across all active rooms concurrently with zero synchronous DB I/O on the reveal path.
/// </summary>
public sealed class RoomTickProcessor(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    GameFlowService flowService,
    PlaybackCoordinator playbackCoordinator,
    SummaryAutoAdvanceService summaryAutoAdvance,
    TimeProvider timeProvider,
    ILogger<RoomTickProcessor>? logger = null)
{
    private readonly ILogger<RoomTickProcessor> _logger = logger ?? NullLogger<RoomTickProcessor>.Instance;

    public async Task ProcessTickAsync(CancellationToken cancellationToken = default)
    {
        RoomRuntimeState? singleRoom = null;
        bool singleIsSummary = false;
        List<Task>? tickTasks = null;

        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isPlaying = state.IsPlaying;
            bool isAutoSummary = !isPlaying && state.IsSummaryPhase && state.AutoAdvanceEnabled;
            if (!isPlaying && !isAutoSummary)
            {
                continue;
            }

            if (singleRoom is null)
            {
                singleRoom = state;
                singleIsSummary = isAutoSummary;
            }
            else
            {
                tickTasks ??=
                [
                    singleIsSummary
                        ? summaryAutoAdvance.ProcessSummaryTickSafeAsync(singleRoom, cancellationToken)
                        : ProcessRoomTickSafeAsync(singleRoom, cancellationToken)
                ];
                tickTasks.Add(
                    isAutoSummary
                        ? summaryAutoAdvance.ProcessSummaryTickSafeAsync(state, cancellationToken)
                        : ProcessRoomTickSafeAsync(state, cancellationToken));
            }
        }

        if (tickTasks is not null)
        {
            await Task.WhenAll(tickTasks);
        }
        else if (singleRoom is not null)
        {
            await (singleIsSummary
                ? summaryAutoAdvance.ProcessSummaryTickSafeAsync(singleRoom, cancellationToken)
                : ProcessRoomTickSafeAsync(singleRoom, cancellationToken));
        }
    }

    private async Task ProcessRoomTickSafeAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        try
        {
            await ProcessRoomTickAsync(state, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while ticking room {RoomCode}.", state.RoomCode);
        }
    }

    private async Task ProcessRoomTickAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        RoomTickOutcome outcome;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            outcome = RoomTickDecisions.EvaluateRoomTick(state, now);
            roomLock.Release(); // Hot-path invariant: release per-room lock before reveal chunk broadcasts or DB persistence.
        }

        await (outcome switch
        {
            NoTickAction => Task.CompletedTask,
            PauseRoundTickAction pause => playbackCoordinator.DispatchPauseTickAsync(
                state.RoomCode,
                pause.RoundId,
                pause.LastKnownOffsetMs,
                pause.ElapsedMs,
                now,
                cancellationToken),
            RevealCharactersTickAction reveal => broadcaster.BroadcastRevealChunksAsync(
                state.RoomCode,
                reveal.RoundId,
                reveal.Reveals),
            EndRoundTickAction end => flowService.DispatchEndRoundTickAsync(
                state.RoomCode,
                now,
                end,
                cancellationToken)
        });
    }
}
