using Musically.API.Auth;
using Musically.API.Game;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Leagues.InMemory;
using Musically.API.Persistence.Leagues.Postgres;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.InMemory;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Persistence.Music.Connections.InMemory;
using Musically.API.Persistence.Music.Connections.Postgres;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Projectors.InMemory;
using Musically.API.Persistence.Projectors.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.InMemory;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.API.Persistence.Shared;
using Npgsql;

namespace Musically.API.DependencyInjection;

/// <summary>
/// Registers PostgreSQL or in-memory persistence roles while maintaining one shared <see cref="NpgsqlDataSource"/>.
/// </summary>
public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddMusicallyPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        out NpgsqlDataSource? dataSource)
    {
        dataSource = null;
        string? connectionString = configuration["DBConnectionString"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            NpgsqlConnectionStringBuilder csBuilder = new(connectionString);
            if (!connectionString.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase) &&
                !connectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase))
            {
                // Cap default pool below Postgres max_connections=100 so 1,000+ join bursts never exhaust DB slots.
                csBuilder.MaxPoolSize = 50;
            }

            NpgsqlDataSource builtSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
            dataSource = builtSource;
            // Register via factory so ServiceProvider disposes dataSource cleanly after hosted services stop.
            services.AddSingleton<NpgsqlDataSource>(_ => builtSource);
            services.AddScoped<IUserSyncService, UserSyncService>();
            services.AddSingleton<IRoomCreationStore, PostgresRoomCreationStore>();
            services.AddSingleton<IRoomMembershipStore, PostgresRoomMembershipStore>();
            services.AddSingleton<IRoomRosterReader, PostgresRoomRosterReader>();
            services.AddSingleton<IRoundStore, PostgresRoundStore>();
            services.AddSingleton<IPlaybackStateStore, PostgresPlaybackStateStore>();
            services.AddSingleton<IRoomLifecycleStore, PostgresRoomLifecycleStore>();
            services.AddSingleton<IModerationStore, PostgresModerationStore>();
            services.AddSingleton<IPlayerPresenceStore, PostgresPlayerPresenceStore>();
            services.AddSingleton<IRoomRecoveryStore, PostgresRoomRecoveryStore>();
            services.AddSingleton<IRoomEventStore, PostgresRoomEventStore>();
            services.AddSingleton<IMusicConnectionStore, PostgresMusicConnectionStore>();
            services.AddSingleton<ITrackCatalogService, PostgresTrackCatalogService>();
            services.AddSingleton<ILeagueStore, PostgresLeagueStore>();
            services.AddSingleton<ILeagueInviteStore, PostgresLeagueInviteStore>();
            services.AddSingleton<ILeagueTeamStore, PostgresLeagueTeamStore>();
            services.AddSingleton<ILeagueStandingsStore, PostgresLeagueStandingsStore>();
            services.AddSingleton<ISeasonStore, PostgresSeasonStore>();
            services.AddSingleton<IRoomEventProjectorBackend, PostgresRoomEventProjectorBackend>();
            services.AddSingleton<IRoomEventRelationalProjector, RoomEventRelationalProjector>();
            services.AddSingleton<RoomEventPersistenceHostedService>();
            services.AddSingleton<IRoomEventSink>(sp => sp.GetRequiredService<RoomEventPersistenceHostedService>());
            services.AddHostedService(sp => sp.GetRequiredService<RoomEventPersistenceHostedService>());
        }
        else
        {
            services.AddSingleton<InMemoryRoomDatabase>();
            services.AddSingleton<IRoomCreationStore, InMemoryRoomCreationStore>();
            services.AddSingleton<IRoomMembershipStore, InMemoryRoomMembershipStore>();
            services.AddSingleton<IRoomRosterReader, InMemoryRoomRosterReader>();
            services.AddSingleton<IRoundStore, InMemoryRoundStore>();
            services.AddSingleton<IPlaybackStateStore, InMemoryPlaybackStateStore>();
            services.AddSingleton<IRoomLifecycleStore, InMemoryRoomLifecycleStore>();
            services.AddSingleton<IModerationStore, InMemoryModerationStore>();
            services.AddSingleton<IPlayerPresenceStore, InMemoryPlayerPresenceStore>();
            services.AddSingleton<IRoomRecoveryStore, InMemoryRoomRecoveryStore>();
            services.AddSingleton<IRoomEventStore, InMemoryRoomEventStore>();
            services.AddSingleton<IMusicConnectionStore, InMemoryMusicConnectionStore>();
            services.AddSingleton<ITrackCatalogService, InMemoryTrackCatalogService>();
            services.AddSingleton<ILeagueStore, InMemoryLeagueStore>();
            services.AddSingleton<ILeagueInviteStore, InMemoryLeagueInviteStore>();
            services.AddSingleton<ILeagueTeamStore, InMemoryLeagueTeamStore>();
            services.AddSingleton<ILeagueStandingsStore, InMemoryLeagueStandingsStore>();
            services.AddSingleton<ISeasonStore, InMemorySeasonStore>();
            services.AddSingleton<IRoomEventProjectorBackend, InMemoryRoomEventProjectorBackend>();
            services.AddSingleton<IRoomEventRelationalProjector, RoomEventRelationalProjector>();
            services.AddSingleton<IRoomEventSink, InMemoryRoomEventSink>();
        }

        return services;
    }
}
