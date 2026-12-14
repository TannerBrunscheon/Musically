using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Moderation;

/// <summary>
/// Manages host-only player moderation: searchable roster, per-round public-ID score adjustments, and kicks.
/// </summary>
public sealed class RoomModerationService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IModerationStore moderation,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public async Task<ModerationRosterPageDto> GetModerationRosterAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        return ModerationDecisions.BuildRosterPage(state, hostUserId, hostToken, search, page, pageSize);
    }

    public async Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (deltaPoints == 0)
        {
            throw new ArgumentException("Score adjustment delta must be non-zero.", nameof(deltaPoints));
        }

        if (deltaPoints is < -100_000 or > 100_000)
        {
            throw new ArgumentException("Score adjustment delta must be between -100,000 and +100,000.", nameof(deltaPoints));
        }

        RoomRuntimeState state = registry.RequireRoom(roomCode);
        string? normalizedReason = ModerationDecisions.NormalizeReason(reason);
        AdjustScoreDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = ModerationDecisions.DecideAdjustScore(
                state,
                hostUserId,
                hostToken,
                playerId,
                gameRoundNumber,
                deltaPoints,
                normalizedReason,
                _timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        await moderation.PersistScoreAdjustmentAsync(dispatch.PersistenceRequest, cancellationToken);
        await broadcaster.HostAndDisplay(dispatch.RoomCode)
            .RoomRosterUpdated(dispatch.ActivePlayerCount, dispatch.TopPlayers);
        await broadcaster.Room(dispatch.RoomCode)
            .StandingsUpdated(dispatch.UpdatedSummary, dispatch.TopPlayers);

        return dispatch.UpdatedPlayer;
    }

    public async Task KickPlayerAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        string? normalizedReason = ModerationDecisions.NormalizeReason(reason);
        KickPlayerDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = ModerationDecisions.DecideKickPlayer(
                state,
                hostUserId,
                hostToken,
                playerId,
                normalizedReason,
                registry.Connections,
                _timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        await moderation.PersistPlayerKickAsync(dispatch.PersistenceRequest, cancellationToken);

        string playersGroup = GameGroupNames.PlayersGroup(dispatch.RoomCode);
        foreach (string connId in dispatch.EvictedConnectionIds)
        {
            await broadcaster.Client(connId).KickedFromRoom(dispatch.RoomCode, "Removed from room");
            await broadcaster.RemoveFromGroupAsync(connId, playersGroup, cancellationToken);
        }

        await broadcaster.HostAndDisplay(dispatch.RoomCode)
            .RoomRosterUpdated(dispatch.ActivePlayerCount, dispatch.TopPlayers);
        await broadcaster.Room(dispatch.RoomCode)
            .StandingsUpdated(dispatch.UpdatedSummary, dispatch.TopPlayers);
    }
}
