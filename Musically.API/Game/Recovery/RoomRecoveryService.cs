using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Recovery;

/// <summary>
/// [Layer 3] Startup abandoned-room claim coordinator and test/heartbeat recovery trigger
/// activating recovered rooms directly onto <see cref="IRoomGrain"/> instances without per-room mutexes.
/// </summary>
[EngineLayer(EngineTier.Feature, "Abandoned room startup claim & grain recovery coordinator")]
public sealed class RoomRecoveryService(
    IGrainFactory grains,
    ActiveRoomRegistry activeRooms,
    IRoomRecoveryStore roomRecovery,
    ILogger<RoomRecoveryService>? logger = null)
{
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);

    private readonly ILogger<RoomRecoveryService> _logger = logger ?? NullLogger<RoomRecoveryService>.Instance;
    private int _hasCompletedStartupRecovery;

    public async Task RecoverAbandonedRoomsAsync(
        bool includeOwnedOnStartup,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<RecoveredRoomRecord> claimed = await roomRecovery.ClaimAbandonedActiveRoomsAsync(
            activeRooms.OwnerInstanceId,
            AbandonedRoomThreshold,
            includeOwnedOnStartup,
            cancellationToken);

        if (claimed.Count > 0)
        {
            _logger.LogInformation(
                "Activating {Count} abandoned/recovered room grain(s) on instance {InstanceId} (startup={IsStartup}).",
                claimed.Count,
                activeRooms.OwnerInstanceId,
                includeOwnedOnStartup);

            await Task.WhenAll(claimed.Select(r =>
                grains.GetGrain<IRoomGrain>(r.RoomCode).RecoverAbandonedRoomAsync(r)));
        }
    }

    public async Task ProcessHeartbeatAndRecoveryAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> activeCodes = activeRooms.GetActiveRoomCodes();
        if (activeCodes.Count > 0)
        {
            await Task.WhenAll(activeCodes.Select(code =>
                grains.GetGrain<IRoomGrain>(code).PublishHeartbeatIfActiveAsync()));
        }

        bool isStartupSweep = Interlocked.Exchange(ref _hasCompletedStartupRecovery, 1) == 0;
        await RecoverAbandonedRoomsAsync(isStartupSweep, cancellationToken);
    }
}
