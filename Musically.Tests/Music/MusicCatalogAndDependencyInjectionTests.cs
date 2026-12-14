using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Musically.API.DependencyInjection;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Guessing;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Playback;
using Musically.API.Game.Recovery;
using Musically.API.Game.Replay;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Music.Spotify;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.InMemory;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Persistence.Music.Connections.InMemory;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.InMemory;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.Shared;

namespace Musically.Tests.Music;

public sealed class MusicCatalogAndDependencyInjectionTests
{
    [Fact]
    public async Task InMemoryTrackCatalogService_ValidatesCrudUpdatesAndExternalUpserts()
    {
        InMemoryRoomDatabase db = new([]);
        InMemoryTrackCatalogService catalog = new(db);

        Assert.True(await catalog.CreateTrackAsync(new CreateTrackInput("local", null, "  ", null, "Artist", null, null)) is TrackValidationError);
        Assert.True(await catalog.CreateTrackAsync(new CreateTrackInput("local", null, "Track", null, "Artist", null, null, DurationMs: 0)) is TrackValidationError);

        CreateTrackOutcome createdOutcome = await catalog.CreateTrackAsync(
            new CreateTrackInput("local", null, "Dawn Echoes (Remastered 2024)", null, "Solstice", null, "/media/dawn", 0, 30000));
        CatalogTrackRecord created = Assert.IsType<CatalogTrackRecord>(createdOutcome.Value);
        Assert.Equal("Dawn Echoes", created.CleanTitle);

        UpdateTrackOutcome patchedOutcome = await catalog.UpdateTrackAsync(
            created.TrackId,
            new UpdateTrackInput(RawTitle: "Dawn Echoes (Live)", StartOffsetMs: 5000));
        CatalogTrackRecord patched = Assert.IsType<CatalogTrackRecord>(patchedOutcome.Value);
        Assert.Equal("Dawn Echoes", patched.CleanTitle);
        Assert.Equal(5000, patched.StartOffsetMs);

        Assert.True(await catalog.UpdateTrackAsync(Guid.NewGuid(), new UpdateTrackInput(IsActive: false)) is TrackNotFound);
        Assert.True(await catalog.DeleteTrackAsync(created.TrackId) is DeletedTrackResult);
        Assert.True(await catalog.DeleteTrackAsync(created.TrackId) is TrackNotFound);
    }

    [Fact]
    public void ServiceCollectionExtensions_RegisterInMemoryPersistenceProvidersAndEngineCleanly()
    {
        (int siloPort, int gatewayPort) = Musically.Tests.Infrastructure.EngineTestHarness.AllocateOrleansPortPair();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>());
        builder.Services.AddDataProtection();
        builder.Services.AddSignalR();
        builder.Services.AddMusicallyPersistence(builder.Configuration, out var dataSource);
        builder.Services.AddMusicallyMusicProviders(builder.Configuration);
        builder.Services.AddMusicallyGameEngine();
        builder.UseOrleans(silo => silo.UseLocalhostClustering(
            siloPort,
            gatewayPort,
            serviceId: "musically-di-test",
            clusterId: $"di-{Guid.NewGuid():N}"));

        Assert.Null(dataSource);
        using IHost host = builder.Build();
        IServiceProvider provider = host.Services;

        Assert.IsType<InMemoryRoomCreationStore>(provider.GetRequiredService<IRoomCreationStore>());
        Assert.IsType<InMemoryRoundStore>(provider.GetRequiredService<IRoundStore>());
        Assert.IsType<InMemoryTrackCatalogService>(provider.GetRequiredService<ITrackCatalogService>());
        Assert.IsType<InMemoryMusicConnectionStore>(provider.GetRequiredService<IMusicConnectionStore>());
        Assert.IsType<InMemoryRoomEventSink>(provider.GetRequiredService<IRoomEventSink>());
        Assert.IsType<RoomEventRelationalProjector>(provider.GetRequiredService<IRoomEventRelationalProjector>());
        Assert.NotNull(provider.GetRequiredService<IMusicProviderRegistry>().GetRequiredProvider("local"));
        Assert.NotNull(provider.GetRequiredService<IMusicProviderRegistry>().GetRequiredProvider("spotify"));
        Assert.NotNull(provider.GetRequiredService<ConnectionPresenceService>());
        Assert.NotNull(provider.GetRequiredService<RoomLifecycleService>());
        Assert.NotNull(provider.GetRequiredService<RoomMembershipService>());
        Assert.NotNull(provider.GetRequiredService<GameFlowService>());
        Assert.NotNull(provider.GetRequiredService<PlaybackCoordinator>());
        Assert.NotNull(provider.GetRequiredService<GuessEvaluationService>());
        Assert.NotNull(provider.GetRequiredService<ActiveRoomRegistry>());
        Assert.NotNull(provider.GetRequiredService<RoomGrainLifecycleHandler>());
        Assert.NotNull(provider.GetRequiredService<RoomGrainPlaybackHandler>());
        Assert.NotNull(provider.GetRequiredService<RoomGrainRoundHandler>());
        Assert.NotNull(provider.GetRequiredService<RoomGrainEdgeHandler>());
        Assert.NotNull(provider.GetRequiredService<RoomRecoveryService>());
        Assert.NotNull(provider.GetRequiredService<RoomReplayService>());
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), s => s.GetType().Name.Contains("RoomTick", StringComparison.Ordinal));
        Assert.Contains(provider.GetServices<IHostedService>(), s => s is LocalDemoTrackSeeder);
    }
}
