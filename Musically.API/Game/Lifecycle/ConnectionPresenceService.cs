using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// Manages SignalR connection bindings, room-switch unbinds, and player disconnect presence transitions
/// over <see cref="RoomRegistry"/>.
/// </summary>
public sealed class ConnectionPresenceService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IPlayerPresenceStore playerPresence,
    TimeProvider timeProvider)
{
    public async Task HandleDisconnectAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        if (!registry.Connections.TryRemove(connectionId, out ConnectionBinding? binding) ||
            !registry.Rooms.TryGetValue(binding.RoomCode, out RoomRuntimeState? state))
        {
            return;
        }

        DisconnectOutcome outcome;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            outcome = LifecycleDecisions.DecideDisconnect(state, binding, connectionId, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        if (outcome is DisconnectedPlayerPresence player)
        {
            await playerPresence.UpdatePlayerConnectionAsync(
                player.RoomCode,
                player.PlayerSessionId,
                isConnected: false,
                cancellationToken);

            await broadcaster.HostAndDisplay(player.RoomCode)
                .RoomRosterUpdated(player.ActivePlayerCount, player.TopPlayers);
        }
    }

    internal async Task UnbindIfChangedAsync(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId,
        CancellationToken cancellationToken)
    {
        if (registry.IsSameBinding(connectionId, targetRoomCode, role, playerSessionId))
        {
            return;
        }

        await HandleDisconnectAsync(connectionId, cancellationToken);
    }
}
