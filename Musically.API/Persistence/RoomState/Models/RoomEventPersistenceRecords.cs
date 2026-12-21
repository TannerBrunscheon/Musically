namespace Musically.API.Persistence.RoomState;

public sealed record PersistedRoomEventRecord(
    string RoomCode,
    long Seq,
    string EventType,
    int SchemaVersion,
    string PayloadJson,
    DateTimeOffset OccurredAtUtc);

public sealed record PersistedRoomSnapshotRecord(
    string RoomCode,
    long Seq,
    int SchemaVersion,
    string SnapshotJson,
    DateTimeOffset UpdatedAtUtc);

public sealed record RoomEventTailResult(
    PersistedRoomSnapshotRecord? Snapshot,
    IReadOnlyList<PersistedRoomEventRecord> TailEvents);
