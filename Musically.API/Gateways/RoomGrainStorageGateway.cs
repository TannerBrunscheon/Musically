using Musically.API.Game.Grains;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Gateways;

/// <summary>
/// Edge gateway implementing Layer 3 grain heartbeat and cold event-log read ports over persistence stores.
/// </summary>
public sealed class RoomGrainStorageGateway(
    IRoomLifecycleStore roomLifecycle,
    IRoomEventStore? roomEventStore = null) : IRoomHeartbeatGateway, IRoomEventReaderGateway
{
    public Task PublishHeartbeatAsync(
        string roomCode,
        string ownerInstanceId,
        CancellationToken cancellationToken = default) =>
        roomLifecycle.UpdateHeartbeatsAsync([roomCode], ownerInstanceId, cancellationToken);

    public async Task<(string? SnapshotJson, long SnapshotSeq, int SnapshotSchemaVersion, IReadOnlyList<(long Seq, string RoomCode, DateTimeOffset OccurredAtUtc, int SchemaVersion, string EventType, string PayloadJson)> TailEvents)> LoadSnapshotAndTailAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        if (roomEventStore is null)
        {
            return (null, 0, 0, []);
        }

        RoomEventTailResult tail = await roomEventStore.LoadSnapshotAndTailAsync(roomCode, cancellationToken);
        var mappedTail = tail.TailEvents
            .Select(e => (e.Seq, e.RoomCode, e.OccurredAtUtc, e.SchemaVersion, e.EventType, e.PayloadJson))
            .ToArray();
        return (tail.Snapshot?.SnapshotJson, tail.Snapshot?.Seq ?? 0, tail.Snapshot?.SchemaVersion ?? 0, mappedTail);
    }
}
