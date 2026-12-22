using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Per-room ordered event stream supporting atomic append-and-apply transitions and pure left-fold replay.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Per-room ordered causal event stream")]
public sealed class RoomEventStream
{
    private readonly List<RoomEventEnvelope> _envelopes = [];

    public IReadOnlyList<RoomEventEnvelope> Envelopes => _envelopes;

    public long LastSeq { get; private set; }

    internal RoomEventEnvelope AppendAndApply(
        RoomRuntimeState state,
        RoomEvent payload,
        DateTimeOffset occurredAtUtc)
    {
        ArgumentNullException.ThrowIfNull(state);

        long nextSeq = LastSeq + 1;
        RoomEventEnvelope envelope = new(
            nextSeq,
            state.RoomCode,
            occurredAtUtc,
            RoomEventEnvelope.CurrentSchemaVersion,
            payload);

        RoomEventReducer.Apply(state, envelope);
        _envelopes.Add(envelope);
        LastSeq = nextSeq;
        return envelope;
    }

    internal void RestoreSnapshotCursor(long snapshotSeq)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(snapshotSeq);
        _envelopes.Clear();
        LastSeq = snapshotSeq;
    }

    internal void ApplyReplayedEnvelope(RoomRuntimeState state, RoomEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(envelope);

        if (envelope.Seq <= LastSeq)
        {
            throw new InvalidOperationException(
                $"Out-of-order replay envelope for room '{state.RoomCode}': seq {envelope.Seq} <= last seq {LastSeq}.");
        }

        RoomEventReducer.Apply(state, envelope);
        _envelopes.Add(envelope);
        LastSeq = envelope.Seq;
    }

    public static RoomRuntimeState Replay(IEnumerable<RoomEventEnvelope> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        RoomRuntimeState? state = events.Aggregate<RoomEventEnvelope, RoomRuntimeState?>(
            seed: null,
            func: (current, envelope) =>
            {
                current ??= CreateInitialState(envelope);
                current.EventStream.ApplyReplayedEnvelope(current, envelope);
                return current;
            });

        return state ?? throw new ArgumentException("Cannot replay an empty room event stream.", nameof(events));
    }

    internal static RoomRuntimeState CreateInitialState(RoomEventEnvelope firstEnvelope)
    {
        ArgumentNullException.ThrowIfNull(firstEnvelope);

        if (firstEnvelope.Payload is not RoomCreatedEvent created)
        {
            throw new InvalidOperationException(
                $"Event stream must start with {nameof(RoomCreatedEvent)}, found {firstEnvelope.Payload.GetType().Name}.");
        }

        return new RoomRuntimeState(
            firstEnvelope.RoomCode,
            created.HostUserId,
            created.HostName,
            created.HostTokenHash,
            created.TotalRounds,
            created.SongsPerRound,
            createdAtUtc: firstEnvelope.OccurredAtUtc,
            options: created.Options);
    }
}
