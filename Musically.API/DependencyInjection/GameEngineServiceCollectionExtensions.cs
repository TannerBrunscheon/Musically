using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Guessing;
using Musically.API.Game.Hosting;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Moderation;
using Musically.API.Game.Options;
using Musically.API.Game.Playback;
using Musically.API.Game.Queue;
using Musically.API.Game.Recovery;
using Musically.API.Game.Replay;
using Musically.API.Game.Stage;
using Musically.API.Hubs;

namespace Musically.API.DependencyInjection;

/// <summary>
/// Registers the Layer 0..4 acyclic engine kernel, collaborators, exception filter, and tick hosted service.
/// </summary>
public static class GameEngineServiceCollectionExtensions
{
    public static IServiceCollection AddMusicallyGameEngine(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ConnectionBindingRegistry>();
        services.AddSingleton<ActiveRoomRegistry>();
        services.AddSingleton<RoomRegistry>();
        services.AddSingleton<RoomBroadcaster>();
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
        services.AddSingleton<SummaryAutoAdvanceService>();
        services.AddSingleton<RoomGrainLifecycleHandler>();
        services.AddSingleton<RoomGrainPlaybackHandler>();
        services.AddSingleton<RoomGrainRoundHandler>();
        services.AddSingleton<RoomGrainEdgeHandler>();
        services.AddSingleton<RoomTickProcessor>();
        services.AddSingleton<RoomRecoveryService>();
        services.AddSingleton<RoomReplayService>();
        services.AddSingleton<GameHubExceptionFilter>();
        services.AddHostedService<RoomTickHostedService>();
        return services;
    }
}
