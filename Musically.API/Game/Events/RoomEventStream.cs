namespace Musically.API.Game.Events;

/// <summary>
/// Per-room ordered event stream (guarded externally by <see cref="RoomRuntimeState.SyncLock"/>)
/// supporting atomic append-and-apply transitions and pure left-fold replay.
/// </summary>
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
                if (current is null)
                {
                    if (envelope.Payload is not RoomCreatedEvent created)
                    {
                        throw new InvalidOperationException(
                            $"Event stream must start with {nameof(RoomCreatedEvent)}, found {envelope.Payload.GetType().Name}.");
                    }

                    current = new RoomRuntimeState(
                        envelope.RoomCode,
                        created.HostUserId,
                        created.HostName,
                        created.HostTokenHash,
                        created.TotalRounds,
                        created.SongsPerRound,
                        created.ScoringMode,
                        createdAtUtc: envelope.OccurredAtUtc);
                }

                current.EventStream.ApplyReplayedEnvelope(current, envelope);
                return current;
            });

        return state ?? throw new ArgumentException("Cannot replay an empty room event stream.", nameof(events));
    }
}
