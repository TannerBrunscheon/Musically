namespace Musically.API.Persistence.RoomState;

/// <summary>
/// Append-only persistence store for causal room events and monotonic round-boundary snapshots.
/// </summary>
public interface IRoomEventStore
{
    Task AppendEventsAsync(
        IReadOnlyList<PersistedRoomEventRecord> events,
        CancellationToken cancellationToken = default);

    Task UpsertSnapshotAsync(
        PersistedRoomSnapshotRecord snapshot,
        CancellationToken cancellationToken = default);

    Task<RoomEventTailResult> LoadSnapshotAndTailAsync(
        string roomCode,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PersistedRoomEventRecord>> LoadAllEventsAsync(
        string roomCode,
        CancellationToken cancellationToken = default);
}
