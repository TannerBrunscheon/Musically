using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Musically.API.DependencyInjection;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Gateways;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Persistence.Music.Connections.Postgres;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;

namespace Musically.Tests.Music;

public sealed class MusicCatalogAndDependencyInjectionTests
{
    [Fact]
    public void AddMusicallyPersistence_ThrowsInvalidOperationException_WhenConnectionStringMissing()
    {
        ServiceCollection services = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => services.AddMusicallyPersistence(configuration, out _));
        Assert.Contains("DBConnectionString", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ServiceCollectionExtensions_RegisterPostgresPersistenceProvidersAndEngineCleanly()
    {
        string connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB")
            ?? "Host=localhost;Port=5432;Database=musicallydb;Username=musicallyuser;Password=localdevpassword";
        (int siloPort, int gatewayPort) = Musically.Tests.Infrastructure.EngineTestHarness.AllocateOrleansPortPair();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DBConnectionString"] = connectionString
        });
        builder.Services.AddDataProtection();
        builder.Services.AddSignalR();
        builder.Services.AddMusicallyPersistence(builder.Configuration, out Npgsql.NpgsqlDataSource dataSource);
        builder.Services.AddMusicallyMusicProviders(builder.Configuration);
        builder.Services.AddMusicallyGameEngine();
        builder.UseOrleans(silo => silo.UseLocalhostClustering(
            siloPort,
            gatewayPort,
            serviceId: "musically-di-test",
            clusterId: $"di-{Guid.NewGuid():N}"));

        Assert.NotNull(dataSource);
        using IHost host = builder.Build();
        IServiceProvider provider = host.Services;

        Assert.IsType<PostgresRoomCreationStore>(provider.GetRequiredService<IRoomCreationStore>());
        Assert.IsType<PostgresRoundStore>(provider.GetRequiredService<IRoundStore>());
        Assert.IsType<PostgresTrackCatalogService>(provider.GetRequiredService<ITrackCatalogService>());
        Assert.IsType<PostgresMusicConnectionStore>(provider.GetRequiredService<IMusicConnectionStore>());
        Assert.IsType<RoomEventPersistenceHostedService>(provider.GetRequiredService<IRoomEventSink>());
        Assert.IsType<RoomEventRelationalProjector>(provider.GetRequiredService<IRoomEventRelationalProjector>());
        Assert.NotNull(provider.GetRequiredService<IMusicProviderRegistry>().GetRequiredProvider("local"));
        Assert.NotNull(provider.GetRequiredService<IMusicProviderRegistry>().GetRequiredProvider("spotify"));
        Assert.NotNull(provider.GetRequiredService<ConnectionPresenceService>());
        Assert.NotNull(provider.GetRequiredService<RoomLifecycleService>());
        Assert.NotNull(provider.GetRequiredService<RoomMembershipService>());
        Assert.NotNull(provider.GetRequiredService<GameFlowService>());
        Assert.NotNull(provider.GetRequiredService<PlaybackCoordinator>());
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
