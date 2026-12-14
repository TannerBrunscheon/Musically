using System.Collections.Concurrent;

namespace Musically.API.Game.Engine;

/// <summary>
/// Lightweight index of currently activated room grain codes on this silo host
/// so cross-room guest session linking and roster lookups avoid unnecessary grain activations.
/// </summary>
public sealed class ActiveRoomRegistry
{
    private readonly ConcurrentDictionary<string, byte> _activeRooms = new(StringComparer.Ordinal);

    public void RegisterActivated(string roomCode) =>
        _activeRooms.TryAdd(roomCode, 0);

    public void UnregisterDeactivated(string roomCode) =>
        _activeRooms.TryRemove(roomCode, out _);

    public bool IsActive(string roomCode) =>
        _activeRooms.ContainsKey(roomCode);

    public IReadOnlyList<string> GetActiveRoomCodes() =>
        _activeRooms.Keys.ToArray();
}
