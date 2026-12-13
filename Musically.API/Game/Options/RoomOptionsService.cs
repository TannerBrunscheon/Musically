using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Options;

/// <summary>
/// Manages host-only live room option updates and auto-advance toggles.
/// </summary>
public sealed class RoomOptionsService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    TimeProvider timeProvider)
{
    public async Task SetAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool enabled,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        CancellationToken cancellationToken = default) =>
        _ = await UpdateRoomOptionsAsync(
            roomCode,
            hostUserId,
            hostToken,
            new UpdateRoomOptionsInputDto(
                AutoAdvanceEnabled: enabled,
                SummaryDurationMs: summaryDurationMs),
            cancellationToken);

    public async Task<RoomOptionsDto> UpdateRoomOptionsAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        UpdateRoomOptionsInputDto options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        int? validatedRevealMs = options.ScoreboardRevealIntervalMs.HasValue
            ? ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs.Value)
            : null;

        RoomRuntimeState state = registry.RequireRoom(roomCode);
        UpdatedRoomOptionsDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = RoomOptionsDecisions.DecideUpdateRoomOptions(
                state,
                hostUserId,
                hostToken,
                options,
                validatedRevealMs,
                timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        await roomLifecycle.UpdateRoomOptionsAsync(dispatch.PersistenceRequest, cancellationToken);
        await broadcaster.Room(dispatch.RoomCode).RoomOptionsUpdated(dispatch.UpdatedOptions);
        return dispatch.UpdatedOptions;
    }
}
