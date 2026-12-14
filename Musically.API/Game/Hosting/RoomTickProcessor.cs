using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Hosting;

/// <summary>
/// [Layer 4] Deterministic test-callable tick coordinator forwarding active room ticks onto <see cref="IRoomGrain"/>.
/// Production `250ms` ticks are self-scheduled by per-grain <c>IGrainTimer</c> instances.
/// </summary>
[EngineLayer(EngineTier.Hosting)]
public sealed class RoomTickProcessor(
    RoomRegistry registry,
    ActiveRoomRegistry activeRooms,
    IGrainFactory grains,
    SummaryAutoAdvanceService summaryAutoAdvance,
    ILogger<RoomTickProcessor>? logger = null)
{
    private readonly ILogger<RoomTickProcessor> _logger = logger ?? NullLogger<RoomTickProcessor>.Instance;

    public async Task ProcessTickAsync(CancellationToken cancellationToken = default)
    {
        HashSet<string> candidateCodes = [];
        foreach (string activeCode in activeRooms.GetActiveRoomCodes())
        {
            candidateCodes.Add(activeCode);
        }

        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            if (state.IsPlaying || (state.IsSummaryPhase && state.AutoAdvanceEnabled))
            {
                candidateCodes.Add(state.RoomCode);
            }
        }

        if (candidateCodes.Count == 0)
        {
            return;
        }

        if (candidateCodes.Count == 1)
        {
            await ProcessRoomTickSafeAsync(candidateCodes.First(), cancellationToken);
            return;
        }

        await Task.WhenAll(candidateCodes.Select(code => ProcessRoomTickSafeAsync(code, cancellationToken)));
    }

    private async Task ProcessRoomTickSafeAsync(string roomCode, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            GrainTickStepResult step = await grains.GetGrain<IRoomGrain>(roomCode).RunTickStepAsync();
            if (step is { RequiresAutoAdvanceStart: true, AutoAdvancePrep: { } prep })
            {
                await summaryAutoAdvance.ExecutePreparedAutoAdvanceAsync(
                    roomCode,
                    step.AutoAdvanceHostUserId,
                    prep,
                    cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while ticking room {RoomCode}.", roomCode);
        }
    }
}
