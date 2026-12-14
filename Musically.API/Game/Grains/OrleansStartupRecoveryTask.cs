using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Orleans.Runtime;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] One-shot Orleans startup task claiming abandoned active rooms in PostgreSQL
/// and activating their <see cref="RoomGrain"/> instances automatically after host restarts.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans one-shot startup abandoned-room recovery task")]
internal sealed class OrleansStartupRecoveryTask(
    IRoomRecoveryTrigger recoveryService,
    ILogger<OrleansStartupRecoveryTask>? logger = null) : IStartupTask
{
    private readonly ILogger<OrleansStartupRecoveryTask> _logger = logger ?? NullLogger<OrleansStartupRecoveryTask>.Instance;

    public async Task Execute(CancellationToken cancellationToken)
    {
        try
        {
            await recoveryService.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Orleans startup recovery task failed while scanning abandoned active rooms.");
        }
    }
}
