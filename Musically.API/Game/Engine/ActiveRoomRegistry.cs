using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Musically.API.Game.Events;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Lightweight index of currently activated room grain codes, host owner ID, and optional <see cref="IRoomEventSink"/>
/// so cross-room guest claims, replay lookups, and recovery avoid maintaining a parallel mutable room dictionary.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class ActiveRoomRegistry
{
    private readonly ConcurrentDictionary<string, byte> _activeRooms = new(StringComparer.Ordinal);

    public string OwnerInstanceId { get; }
    internal IRoomEventSink? EventSink { get; }

    [ActivatorUtilitiesConstructor]
    public ActiveRoomRegistry(IRoomEventSink? eventSink = null)
        : this(ownerInstanceId: null, eventSink)
    {
    }

    public ActiveRoomRegistry(string? ownerInstanceId, IRoomEventSink? eventSink = null)
    {
        OwnerInstanceId = string.IsNullOrWhiteSpace(ownerInstanceId)
            ? ResolveOwnerInstanceId()
            : ownerInstanceId.Trim();
        EventSink = eventSink;
    }

    public static string ResolveOwnerInstanceId() =>
        Environment.GetEnvironmentVariable("RAILWAY_REPLICA_ID") is { Length: > 0 } replicaId
            ? replicaId
            : Environment.MachineName;

    public void RegisterActivated(string roomCode) =>
        _activeRooms.TryAdd(roomCode, 0);

    public void UnregisterDeactivated(string roomCode) =>
        _activeRooms.TryRemove(roomCode, out _);

    public bool IsActive(string roomCode) =>
        _activeRooms.ContainsKey(roomCode);

    public IReadOnlyList<string> GetActiveRoomCodes() =>
        _activeRooms.Keys.ToArray();
}
