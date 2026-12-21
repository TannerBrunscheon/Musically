using Dapper;
using Npgsql;

namespace Musically.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class RoomEngineCollection : ICollectionFixture<RoomEngineDatabaseFixture>
{
    public const string Name = "RoomEngine";
}

public sealed class RoomEngineDatabaseFixture : IAsyncLifetime
{
    private const string SchemaName = "test_room_engine";
    private string? _adminConnectionString;

    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        _adminConnectionString = connectionString;
        await using (NpgsqlConnection adminConn = new(connectionString))
        {
            await adminConn.OpenAsync();
            try
            {
                await adminConn.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
            }
            catch (PostgresException)
            {
                // Ignore concurrent extension creation from sibling fixtures.
            }

            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
            await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
        {
            SearchPath = $"{SchemaName},public"
        };
        DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        string repoRoot = ResolveRepoRoot();
        string[] migrations =
        [
            "V2__core_game_tables.sql",
            "V3__room_music_source.sql",
            "V4__sixty_second_rounds_and_dual_solve.sql",
            "V5__unique_usernames.sql",
            "V6__rounds_and_songs_hierarchy.sql",
            "V7__stage_display_token.sql",
            "V8__round_queued_tracks.sql",
            "V9__room_moderation_and_blocklist.sql",
            "V10__room_options_and_reveal_speed.sql",
            "V11__room_events_and_snapshots.sql",
            "V12__tracks_release_year.sql"
        ];

        await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
        foreach (string migration in migrations)
        {
            string sql = await File.ReadAllTextAsync(
                Path.Combine(repoRoot, "Musically.Database", "migrations", migration));
            await using NpgsqlCommand cmd = new(sql, schemaConn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task ResetTablesAsync()
    {
        if (DataSource is null)
        {
            return;
        }

        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;");
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        if (!string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            await using NpgsqlConnection adminConn = new(_adminConnectionString);
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
        }
    }

    private static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
    }
}
