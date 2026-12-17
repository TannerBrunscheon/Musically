using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Outbound port allowing off-turn grain auto-advance to pick and resolve the next track via <c>Gateways/</c>
/// without importing persistence or music providers into Layer 3.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoundTrackPreparationGateway
{
    Task<(SelectedTrack Selected, SelectedTrack Resolved)> PrepareNextTrackAsync(
        string roomCode,
        StartRoundPreparation prep,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// [Layer 3] Outbound port allowing active room grains to publish liveness heartbeats via <c>Gateways/</c>
/// without directly referencing relational stores.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoomHeartbeatGateway
{
    Task PublishHeartbeatAsync(
        string roomCode,
        string ownerInstanceId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// [Layer 3] Outbound port allowing cold-activating room grains to read event snapshots and tails without importing persistence stores.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoomEventReaderGateway
{
    Task<(string? SnapshotJson, long SnapshotSeq, int SnapshotSchemaVersion, IReadOnlyList<(long Seq, string RoomCode, DateTimeOffset OccurredAtUtc, int SchemaVersion, string EventType, string PayloadJson)> TailEvents)> LoadSnapshotAndTailAsync(
        string roomCode,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// [Layer 3] Outbound startup recovery trigger port invoked by <see cref="OrleansStartupRecoveryTask"/> and implemented by <c>Gateways/</c>.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoomRecoveryTrigger
{
    Task RecoverAbandonedRoomsAsync(
        bool includeOwnedOnStartup,
        CancellationToken cancellationToken = default);
}
