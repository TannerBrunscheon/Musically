using Musically.API.Persistence.Shared;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryRoomEventStore(InMemoryRoomDatabase database) : IRoomEventStore
{
    public Task AppendEventsAsync(
        IReadOnlyList<PersistedRoomEventRecord> events,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        cancellationToken.ThrowIfCancellationRequested();

        foreach (PersistedRoomEventRecord evt in events)
        {
            string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(evt.RoomCode);
            List<PersistedRoomEventRecord> list = database.RoomEvents.GetOrAdd(normalizedCode, _ => []);
            lock (list)
            {
                if (!list.Any(existing => existing.Seq == evt.Seq))
                {
                    list.Add(evt with { RoomCode = normalizedCode });
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task UpsertSnapshotAsync(
        PersistedRoomSnapshotRecord snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(snapshot.RoomCode);
        PersistedRoomSnapshotRecord normalized = snapshot with { RoomCode = normalizedCode };
        database.RoomSnapshots.AddOrUpdate(
            normalizedCode,
            normalized,
            (_, existing) => normalized.Seq >= existing.Seq ? normalized : existing);

        return Task.CompletedTask;
    }

    public Task<RoomEventTailResult> LoadSnapshotAndTailAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        database.RoomSnapshots.TryGetValue(normalizedCode, out PersistedRoomSnapshotRecord? snapshot);
        long afterSeq = snapshot?.Seq ?? 0;

        if (!database.RoomEvents.TryGetValue(normalizedCode, out List<PersistedRoomEventRecord>? list))
        {
            return Task.FromResult(new RoomEventTailResult(snapshot, []));
        }

        PersistedRoomEventRecord[] tail;
        lock (list)
        {
            tail = list
                .Where(e => e.Seq > afterSeq)
                .OrderBy(e => e.Seq)
                .ToArray();
        }

        return Task.FromResult(new RoomEventTailResult(snapshot, tail));
    }

    public Task<IReadOnlyList<PersistedRoomEventRecord>> LoadAllEventsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        if (!database.RoomEvents.TryGetValue(normalizedCode, out List<PersistedRoomEventRecord>? list))
        {
            return Task.FromResult<IReadOnlyList<PersistedRoomEventRecord>>([]);
        }

        PersistedRoomEventRecord[] ordered;
        lock (list)
        {
            ordered = list.OrderBy(e => e.Seq).ToArray();
        }

        return Task.FromResult<IReadOnlyList<PersistedRoomEventRecord>>(ordered);
    }
}
