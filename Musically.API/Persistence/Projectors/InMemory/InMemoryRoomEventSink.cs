using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.Projectors.InMemory;

/// <summary>
/// Synchronous <see cref="IRoomEventSink"/> for InMemory mode that appends event logs and runs
/// <see cref="IRoomEventRelationalProjector"/> immediately against the in-memory database without background delays.
/// </summary>
public sealed class InMemoryRoomEventSink(
    IRoomEventStore eventStore,
    IRoomEventRelationalProjector relationalProjector) : IRoomEventSink
{
    public bool TryEnqueueEvent(RoomEventEnvelope envelope, RoomRelationalProjection? projection = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        (string eventType, string payloadJson) = RoomEventSerializer.SerializePayload(envelope.Payload);
        PersistedRoomEventRecord record = new(
            envelope.RoomCode,
            envelope.Seq,
            eventType,
            envelope.SchemaVersion,
            payloadJson,
            envelope.OccurredAtUtc);

        eventStore.AppendEventsAsync([record], CancellationToken.None).GetAwaiter().GetResult();
        relationalProjector.ProjectEventsAsync([new ProjectedRoomEventItem(envelope, projection)], CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        return true;
    }

    public bool TryEnqueueSnapshot(RoomRuntimeSnapshot snapshot, long seq, DateTimeOffset updatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string snapshotJson = RoomSnapshotMapper.Serialize(snapshot);
        PersistedRoomSnapshotRecord record = new(
            snapshot.RoomCode,
            seq,
            RoomRuntimeSnapshot.CurrentSchemaVersion,
            snapshotJson,
            updatedAtUtc);

        eventStore.UpsertSnapshotAsync(record, CancellationToken.None).GetAwaiter().GetResult();
        return true;
    }

    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return Task.CompletedTask;
    }
}
