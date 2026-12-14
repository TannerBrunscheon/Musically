using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Musically.API.Game;

namespace Musically.API.Hubs;

/// <summary>
/// Tracks live SignalR transport connection bindings on the current API node
/// (<c>connectionId -&gt; RoomCode, Role, PlayerSessionId</c>) so disconnects route cleanly to the owning room grain.
/// </summary>
public sealed class ConnectionBindingRegistry
{
    public ConcurrentDictionary<string, ConnectionBinding> Connections { get; } = new(StringComparer.Ordinal);

    public bool TryRemove(string connectionId, [NotNullWhen(true)] out ConnectionBinding? binding) =>
        Connections.TryRemove(connectionId, out binding);

    public void Set(string connectionId, ConnectionBinding binding) =>
        Connections[connectionId] = binding;

    public bool IsSameBinding(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId) =>
        !Connections.TryGetValue(connectionId, out ConnectionBinding? existing) ||
        (string.Equals(existing.RoomCode, targetRoomCode, StringComparison.Ordinal) &&
         existing.Role == role &&
         string.Equals(existing.PlayerSessionId, playerSessionId, StringComparison.Ordinal));
}
