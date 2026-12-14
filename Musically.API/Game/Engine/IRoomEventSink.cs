using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Non-blocking sink for causal domain events and round-boundary snapshots produced by room grains.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Async room event & snapshot sink contract")]
public interface IRoomEventSink
{
    bool TryEnqueueEvent(RoomEventEnvelope envelope, RoomRelationalProjection? projection = null);

    bool TryEnqueueSnapshot(RoomRuntimeSnapshot snapshot, long seq, DateTimeOffset updatedAtUtc);

    Task DrainAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// [Layer 0] No-op room event sink used in unit tests without persistence stores.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class NoOpRoomEventSink : IRoomEventSink
{
    public bool TryEnqueueEvent(RoomEventEnvelope envelope, RoomRelationalProjection? projection = null)
    {
        _ = envelope;
        _ = projection;
        return true;
    }

    public bool TryEnqueueSnapshot(RoomRuntimeSnapshot snapshot, long seq, DateTimeOffset updatedAtUtc)
    {
        _ = snapshot;
        _ = seq;
        _ = updatedAtUtc;
        return true;
    }

    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return Task.CompletedTask;
    }
}
