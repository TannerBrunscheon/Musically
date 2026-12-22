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
    internal static readonly TimeSpan MaxActiveAbandonmentThreshold = TimeSpan.FromMinutes(65);
    internal static readonly TimeSpan MaxLobbyAbandonmentThreshold = TimeSpan.FromHours(3);

    private readonly ILogger<RoomRecoveryService> _logger = logger ?? NullLogger<RoomRecoveryService>.Instance;

    public async Task RecoverAbandonedRoomsAsync(
        bool includeOwnedOnStartup,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> claimed = await roomRecovery.ClaimAbandonedActiveRoomsAsync(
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

            await Task.WhenAll(claimed.Select(roomCode =>
                grains.GetGrain<IRoomGrain>(roomCode).WakeRecoveredRoomAsync()));
        }
    }
}
