using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Replay;

/// <summary>
/// Resolves finished-room <see cref="GameTapeReplayDto"/> payloads across in-memory
/// <see cref="RoomRegistry"/> rooms, crash-recovered tail streams, and persisted <c>room_events</c>.
/// </summary>
public sealed class RoomReplayService(
    RoomRegistry registry,
    IRoomLifecycleStore roomLifecycle,
    IRoomEventStore roomEventStore,
    IRoomEventSink? eventSink = null)
{
    public async Task<RoomReplayLookupOutcome> GetReplayAsync(
        string? roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = GameGroupNames.NormalizeRoomCode(roomCode);
        if (!GameGroupNames.IsValidRoomCode(normalizedCode))
        {
            return new ReplayRoomNotFound();
        }

        if (registry.TryGetRoom(normalizedCode, out RoomRuntimeState? liveState) && liveState is not null)
        {
            return await BuildFromLiveOrMergedStreamAsync(normalizedCode, liveState, cancellationToken);
        }

        if (eventSink is not null)
        {
            await eventSink.DrainAsync(cancellationToken);
        }

        RoomStatus? persistedStatus = await roomLifecycle.GetRoomStatusAsync(normalizedCode, cancellationToken);
        if (persistedStatus is null)
        {
            return new ReplayRoomNotFound();
        }

        if (persistedStatus != RoomStatus.Finished)
        {
            return new ReplayRoomNotFinished(persistedStatus.Value);
        }

        IReadOnlyList<PersistedRoomEventRecord> persistedRecords = await roomEventStore.LoadAllEventsAsync(
            normalizedCode,
            cancellationToken);

        IReadOnlyList<RoomEventEnvelope> envelopes = DeserializeRecords(persistedRecords);
        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(envelopes);
        return replay is null
            ? new ReplayDataUnavailable()
            : replay;
    }

    private async Task<RoomReplayLookupOutcome> BuildFromLiveOrMergedStreamAsync(
        string normalizedCode,
        RoomRuntimeState liveState,
        CancellationToken cancellationToken)
    {
        RoomStatus status;
        RoomEventEnvelope[] liveEnvelopes;
        await using (await liveState.AcquireLockAsync(cancellationToken))
        {
            status = liveState.Status;
            liveEnvelopes = status == RoomStatus.Finished
                ? [.. liveState.EventStream.Envelopes]
                : [];
        }

        if (status != RoomStatus.Finished)
        {
            return new ReplayRoomNotFinished(status);
        }

        // Complete in-memory timeline starting at seq 1 requires no DB round-trip or async sink wait.
        if (liveEnvelopes.Length > 0 && liveEnvelopes[0].Seq == 1)
        {
            GameTapeReplayDto? inMemoryReplay = GameTapeReplayBuilder.Build(liveEnvelopes);
            return inMemoryReplay is null
                ? new ReplayDataUnavailable()
                : inMemoryReplay;
        }

        // Crash-recovered active room holds only post-snapshot tail envelopes; prepend persisted prefix.
        if (eventSink is not null)
        {
            await eventSink.DrainAsync(cancellationToken);
        }

        IReadOnlyList<PersistedRoomEventRecord> persistedRecords = await roomEventStore.LoadAllEventsAsync(
            normalizedCode,
            cancellationToken);

        IReadOnlyList<RoomEventEnvelope> merged = MergePersistedAndLive(
            DeserializeRecords(persistedRecords),
            liveEnvelopes);

        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(merged);
        return replay is null
            ? new ReplayDataUnavailable()
            : replay;
    }

    private static IReadOnlyList<RoomEventEnvelope> DeserializeRecords(IReadOnlyList<PersistedRoomEventRecord> records)
    {
        if (records.Count == 0)
        {
            return [];
        }

        List<RoomEventEnvelope> envelopes = new(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            PersistedRoomEventRecord record = records[i];
            RoomEvent payload = RoomEventSerializer.DeserializePayload(record.EventType, record.PayloadJson);
            envelopes.Add(new RoomEventEnvelope(
                record.Seq,
                record.RoomCode,
                record.OccurredAtUtc,
                record.SchemaVersion,
                payload));
        }

        return envelopes;
    }

    private static IReadOnlyList<RoomEventEnvelope> MergePersistedAndLive(
        IReadOnlyList<RoomEventEnvelope> persisted,
        RoomEventEnvelope[] live)
    {
        if (live.Length == 0)
        {
            return persisted;
        }

        if (persisted.Count == 0)
        {
            return live;
        }

        Dictionary<long, RoomEventEnvelope> bySeq = new(persisted.Count + live.Length);
        foreach (RoomEventEnvelope env in persisted)
        {
            bySeq[env.Seq] = env;
        }

        foreach (RoomEventEnvelope env in live)
        {
            bySeq.TryAdd(env.Seq, env);
        }

        return [.. bySeq.Values.OrderBy(e => e.Seq)];
    }
}
