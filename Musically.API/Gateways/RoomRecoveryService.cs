using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Gateways;

/// <summary>
/// Edge coordinator claiming abandoned active rooms from PostgreSQL and activating their
/// <see cref="IRoomGrain"/> instances cleanly without per-room mutexes.
/// </summary>
public sealed class RoomRecoveryService(
    IGrainFactory grains,
    ActiveRoomRegistry activeRooms,
    IRoomRecoveryStore roomRecovery,
    ILogger<RoomRecoveryService>? logger = null) : IRoomRecoveryTrigger
{
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MaxActiveAbandonmentThreshold = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan MaxLobbyAbandonmentThreshold = TimeSpan.FromMinutes(60);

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
            cancellationToken,
            MaxActiveAbandonmentThreshold,
            MaxLobbyAbandonmentThreshold);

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
