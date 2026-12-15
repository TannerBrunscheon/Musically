using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Gateways;
using Musically.API.Hubs;

namespace Musically.API.DependencyInjection;

/// <summary>
/// Registers the Layer 0..3 acyclic engine kernel, grain handlers, edge gateways, and exception filter.
/// </summary>
public static class GameEngineServiceCollectionExtensions
{
    public static IServiceCollection AddMusicallyGameEngine(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<GameTimeProvider>();
        services.AddSingleton(RoomLifecycleTimeoutOptions.Default);
        services.AddSingleton<ConnectionBindingRegistry>();
        services.AddSingleton<ActiveRoomRegistry>();
        services.AddSingleton<RoomBroadcaster>();
        services.AddSingleton<IRoundTrackPreparationGateway, RoundTrackPreparationGateway>();
        services.AddSingleton<RoomGrainStorageGateway>();
        services.AddSingleton<IRoomHeartbeatGateway>(sp => sp.GetRequiredService<RoomGrainStorageGateway>());
        services.AddSingleton<IRoomEventReaderGateway>(sp => sp.GetRequiredService<RoomGrainStorageGateway>());
        services.AddSingleton<ConnectionPresenceService>();
        services.AddSingleton<RoomLifecycleService>();
        services.AddSingleton<RoomMembershipService>();
        services.AddSingleton<StageDisplayService>();
        services.AddSingleton<RoomOptionsService>();
        services.AddSingleton<RoomModerationService>();
        services.AddSingleton<RoundQueueService>();
        services.AddSingleton<GameFlowService>();
        services.AddSingleton<PlaybackCoordinator>();
        services.AddSingleton<GuessEvaluationService>();
        services.AddSingleton<RoomRecoveryService>();
        services.AddSingleton<IRoomRecoveryTrigger>(sp => sp.GetRequiredService<RoomRecoveryService>());
        services.AddSingleton<RoomReplayService>();
        services.AddSingleton<RoomGrainLifecycleHandler>();
        services.AddSingleton<RoomGrainPlaybackHandler>();
        services.AddSingleton<RoomGrainRoundHandler>();
        services.AddSingleton<RoomGrainEdgeHandler>();
        services.AddSingleton<GameHubExceptionFilter>();
        return services;
    }
}
