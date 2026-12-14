using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Recovery;

/// <summary>
/// Periodic heartbeat publisher and abandoned-room crash recovery reconstructor.
/// Reconstructs rooms from snapshot + tail <c>room_events</c> when available, falling back to relational recovery for legacy rooms.
/// </summary>
public sealed class RoomRecoveryService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomLifecycleStore roomLifecycle,
    IRoomRecoveryStore roomRecovery,
    TimeProvider timeProvider,
    ILogger<RoomRecoveryService>? logger = null,
    IRoomEventStore? roomEventStore = null)
{
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);

    private readonly ILogger<RoomRecoveryService> _logger = logger ?? NullLogger<RoomRecoveryService>.Instance;
    private int _hasCompletedStartupRecovery;

    public async Task ProcessHeartbeatAndRecoveryAsync(CancellationToken cancellationToken = default)
    {
        List<string> activeRoomCodes = [];
        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            if (state.RequiresHeartbeatPersistence)
            {
                activeRoomCodes.Add(state.RoomCode);
            }
        }

        if (activeRoomCodes.Count > 0)
        {
            await roomLifecycle.UpdateHeartbeatsAsync(activeRoomCodes, registry.OwnerInstanceId, cancellationToken);
            DateTimeOffset now = timeProvider.GetUtcNow();
            foreach (string code in activeRoomCodes)
            {
                if (registry.Rooms.TryGetValue(code, out RoomRuntimeState? state))
                {
                    state.LastHeartbeatPersistedUtc = now;
                }
            }
        }

        bool isStartupSweep = Interlocked.Exchange(ref _hasCompletedStartupRecovery, 1) == 0;
        IReadOnlyList<RecoveredRoomRecord> claimed = await roomRecovery.ClaimAbandonedActiveRoomsAsync(
            registry.OwnerInstanceId,
            AbandonedRoomThreshold,
            includeOwnedOnStartup: isStartupSweep,
            cancellationToken);

        if (claimed.Count > 0)
        {
            await Task.WhenAll(claimed.Select(r => ReconstructRecoveredRoomAsync(r, cancellationToken)));
        }
    }

    private async Task ReconstructRecoveredRoomAsync(
        RecoveredRoomRecord recovered,
        CancellationToken cancellationToken)
    {
        RoomEventTailResult? tail = roomEventStore is not null
            ? await roomEventStore.LoadSnapshotAndTailAsync(recovered.RoomCode, cancellationToken)
            : null;

        if (tail is not null && (tail.Snapshot is not null || tail.TailEvents.Count > 0))
        {
            await ReconstructFromEventStreamAsync(recovered, tail, cancellationToken);
            return;
        }

        bool addedNew = false;
        RoomRuntimeState state = registry.Rooms.GetOrAdd(recovered.RoomCode, _ =>
        {
            addedNew = true;
            RoomRuntimeState created = new(
                recovered.RoomCode,
                recovered.HostUserId,
                recovered.HostName,
                recovered.HostTokenHash,
                recovered.TotalRounds,
                recovered.SongsPerRound,
                recovered.ScoringMode)
            {
                ProviderType = recovered.ProviderType,
                ExternalPlaylistId = recovered.ExternalPlaylistId,
                PlaylistTrackIds = recovered.PlaylistTrackIds,
                DisplayTokenHash = recovered.DisplayTokenHash,
                EndSongEarlyEnabled = recovered.EndSongEarlyEnabled,
                AutoAdvanceEnabled = recovered.AutoAdvanceEnabled,
                SummaryDurationMs = recovered.SummaryDurationMs,
                ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs,
                CurrentRoundNumber = recovered.CurrentRoundNumber,
                CurrentGameRoundNumber = recovered.CurrentGameRoundNumber,
                CurrentSongNumber = recovered.CurrentSongNumber
            };
            created.HydrateRecoveredStatus(recovered.Status);
            RoomRegistry.HydrateRoundPlansUnderLock(created, recovered.RoundPlans);
            created.AttachEventSink(registry.EventSink);
            return created;
        });

        List<CharRevealDto>? catchUpReveals = null;
        Guid roundId = Guid.Empty;
        DateTimeOffset now = timeProvider.GetUtcNow();

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            // Skip if another caller or earlier recovery already hydrated CurrentRound cleanly.
            if (!addedNew && (state.CurrentRound is not null || recovered.CurrentRound is null))
            {
                return;
            }

            RoomRecoveryHydrationHelper.ApplyRoomMetadataUnderLock(state, recovered);
            RoomRecoveryHydrationHelper.RestorePlayersAndBlocklistUnderLock(state, recovered);

            if (recovered.CurrentRound is not null)
            {
                roundId = recovered.CurrentRound.RoundId;
                catchUpReveals = RoomRecoveryHydrationHelper.RestoreCurrentRoundUnderLock(state, recovered, recovered.CurrentRound, now);
            }

            roomLock.Release(); // Hot-path invariant: release per-room lock before logging and catch-up broadcasts.
        }

        _logger.LogInformation(
            "Recovered abandoned room {RoomCode} (status={Status}, round={RoundNumber}) onto instance {InstanceId}.",
            recovered.RoomCode,
            recovered.Status,
            recovered.CurrentRoundNumber,
            registry.OwnerInstanceId);

        if (catchUpReveals is { Count: > 0 } && roundId != Guid.Empty)
        {
            await broadcaster.BroadcastRevealChunksAsync(recovered.RoomCode, roundId, catchUpReveals);
        }
    }

    private async Task ReconstructFromEventStreamAsync(
        RecoveredRoomRecord recovered,
        RoomEventTailResult tail,
        CancellationToken cancellationToken)
    {
        RoomEventEnvelope[] tailEnvelopes = tail.TailEvents
            .Select(e => new RoomEventEnvelope(
                e.Seq,
                e.RoomCode,
                e.OccurredAtUtc,
                e.SchemaVersion,
                RoomEventSerializer.DeserializePayload(e.EventType, e.PayloadJson)))
            .ToArray();

        RoomRuntimeState restored = tail.Snapshot is not null
            ? RoomSnapshotMapper.Restore(
                RoomSnapshotMapper.Deserialize(tail.Snapshot.SnapshotJson),
                tail.Snapshot.Seq,
                tailEnvelopes)
            : RoomEventStream.Replay(tailEnvelopes);

        restored.DisplayTokenHash ??= recovered.DisplayTokenHash;
        RoomRecoveryHydrationHelper.ReconcileRelationalSolvesAndPlayers(restored, recovered);
        restored.AttachEventSink(registry.EventSink);

        bool addedNew = false;
        RoomRuntimeState state = registry.Rooms.GetOrAdd(recovered.RoomCode, _ =>
        {
            addedNew = true;
            return restored;
        });

        List<CharRevealDto>? catchUpReveals = null;
        Guid roundId = Guid.Empty;
        DateTimeOffset now = timeProvider.GetUtcNow();

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            if (!addedNew)
            {
                if (state.CurrentRound is not null || recovered.CurrentRound is null)
                {
                    return;
                }

                // Hydrate stub entry created concurrently before recovery sweep completed.
                RoomRecoveryHydrationHelper.ApplyRoomMetadataUnderLock(state, recovered);
                RoomRecoveryHydrationHelper.RestorePlayersAndBlocklistUnderLock(state, recovered);
                if (recovered.CurrentRound is not null)
                {
                    RoomRecoveryHydrationHelper.RestoreCurrentRoundUnderLock(state, recovered, recovered.CurrentRound, now);
                }
            }

            if (state.IsPlaying)
            {
                state.LastHostHeartbeatUtc = now;
                if (state.HostConnectionIds.Count == 0)
                {
                    state.HostDisconnectedAtUtc ??= now;
                }
            }

            if (state.CurrentRound is { } round)
            {
                roundId = round.RoundId;
                catchUpReveals = RoomRecoveryHydrationHelper.ApplyDueCatchUpReveals(state, round.Schedule, now);
            }

            roomLock.Release(); // Hot-path invariant: release lock before logging & broadcasts.
        }

        _logger.LogInformation(
            "Recovered abandoned room {RoomCode} via event stream (snapshotSeq={SnapshotSeq}, tailCount={TailCount}, status={Status}) onto instance {InstanceId}.",
            recovered.RoomCode,
            tail.Snapshot?.Seq ?? 0,
            tailEnvelopes.Length,
            state.Status,
            registry.OwnerInstanceId);

        if (catchUpReveals is { Count: > 0 } && roundId != Guid.Empty)
        {
            await broadcaster.BroadcastRevealChunksAsync(recovered.RoomCode, roundId, catchUpReveals);
        }
    }
}
