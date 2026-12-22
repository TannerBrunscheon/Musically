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

    public IReadOnlyList<string> GetConnectionIdsForPlayer(string roomCode, Guid publicPlayerId)
    {
        List<string> matches = [];
        foreach ((string connectionId, ConnectionBinding binding) in Connections)
        {
            if (binding.Role == ConnectionRole.Player &&
                string.Equals(binding.RoomCode, roomCode, StringComparison.Ordinal) &&
                binding.PublicPlayerId == publicPlayerId)
            {
                matches.Add(connectionId);
            }
        }

        return matches;
    }

    public void SetPublicPlayerId(string connectionId, string roomCode, Guid publicPlayerId)
    {
        if (Connections.TryGetValue(connectionId, out ConnectionBinding? existing) &&
            string.Equals(existing.RoomCode, roomCode, StringComparison.Ordinal) &&
            existing.Role == ConnectionRole.Player)
        {
            Connections[connectionId] = existing with { PublicPlayerId = publicPlayerId };
        }
    }
}
