using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// [Layer 1] Tracks SignalR edge transport bindings and routes disconnect/room-switch unbinds to the owning <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed class ConnectionPresenceService(
    ConnectionBindingRegistry connectionBindings,
    IGrainFactory grains)
{
    public async Task HandleDisconnectAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (!connectionBindings.TryRemove(connectionId, out ConnectionBinding? binding))
        {
            return;
        }

        await grains.GetGrain<IRoomGrain>(binding.RoomCode)
            .HandleDisconnectAsync(binding.Role, binding.PlayerSessionId, connectionId);
    }

    internal async Task UnbindIfChangedAsync(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId,
        CancellationToken cancellationToken)
    {
        if (connectionBindings.IsSameBinding(connectionId, targetRoomCode, role, playerSessionId))
        {
            return;
        }

        await HandleDisconnectAsync(connectionId, cancellationToken);
    }
}
