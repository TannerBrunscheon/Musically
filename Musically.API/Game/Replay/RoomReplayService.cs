using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Replay;

/// <summary>
/// [Layer 3] Resolves finished-room <see cref="GameTapeReplayDto"/> payloads across active
/// <see cref="IRoomGrain"/> streams, crash-recovered tail merges, and persisted <c>room_events</c>.
/// </summary>
[EngineLayer(EngineTier.Feature, "Lock-free finished-room GameTapeReplayDto lookup coordinator")]
public sealed class RoomReplayService(
    IGrainFactory grains,
    ActiveRoomRegistry activeRooms,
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

        if (activeRooms.IsActive(normalizedCode))
        {
            GrainLiveReplayOutcome live = await grains.GetGrain<IRoomGrain>(normalizedCode)
                .GetLiveReplaySnapshotAsync();

            if (live.HasState)
            {
                return await BuildFromGrainSnapshotAsync(normalizedCode, live, cancellationToken);
            }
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

        IReadOnlyList<RoomEventEnvelope> envelopes = DeserializePersistedRecords(persistedRecords);
        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(envelopes);
        return replay is null
            ? new ReplayDataUnavailable()
            : replay;
    }

    private async Task<RoomReplayLookupOutcome> BuildFromGrainSnapshotAsync(
        string normalizedCode,
        GrainLiveReplayOutcome live,
        CancellationToken cancellationToken)
    {
        if (live.Status != RoomStatus.Finished)
        {
            return new ReplayRoomNotFinished(live.Status);
        }

        IReadOnlyList<RoomEventEnvelope> liveEnvelopes = DeserializeGrainEnvelopes(live.Envelopes);

        // Complete in-memory timeline starting at seq 1 requires no DB round-trip or async sink wait.
        if (liveEnvelopes.Count > 0 && liveEnvelopes[0].Seq == 1)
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
            DeserializePersistedRecords(persistedRecords),
            liveEnvelopes);

        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(merged);
        return replay is null
            ? new ReplayDataUnavailable()
            : replay;
    }

    private static IReadOnlyList<RoomEventEnvelope> DeserializeGrainEnvelopes(IReadOnlyList<GrainReplayEnvelopeDto> records) =>
        DeserializeEnvelopes(records, r => (r.Seq, r.RoomCode, r.OccurredAtUtc, r.SchemaVersion, r.EventType, r.PayloadJson));

    private static IReadOnlyList<RoomEventEnvelope> DeserializePersistedRecords(IReadOnlyList<PersistedRoomEventRecord> records) =>
        DeserializeEnvelopes(records, r => (r.Seq, r.RoomCode, r.OccurredAtUtc, r.SchemaVersion, r.EventType, r.PayloadJson));

    private static IReadOnlyList<RoomEventEnvelope> DeserializeEnvelopes<TRecord>(
        IReadOnlyList<TRecord> records,
        Func<TRecord, (long Seq, string RoomCode, DateTimeOffset OccurredAtUtc, int SchemaVersion, string EventType, string PayloadJson)> selector)
    {
        if (records.Count == 0)
        {
            return [];
        }

        List<RoomEventEnvelope> envelopes = new(records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            (long seq, string code, DateTimeOffset occurredAtUtc, int schemaVersion, string eventType, string payloadJson) = selector(records[i]);
            RoomEvent payload = RoomEventSerializer.DeserializePayload(eventType, payloadJson);
            envelopes.Add(new RoomEventEnvelope(seq, code, occurredAtUtc, schemaVersion, payload));
        }

        return envelopes;
    }

    private static IReadOnlyList<RoomEventEnvelope> MergePersistedAndLive(
        IReadOnlyList<RoomEventEnvelope> persisted,
        IReadOnlyList<RoomEventEnvelope> live)
    {
        if (live.Count == 0)
        {
            return persisted;
        }

        if (persisted.Count == 0)
        {
            return live;
        }

        Dictionary<long, RoomEventEnvelope> bySeq = new(persisted.Count + live.Count);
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
