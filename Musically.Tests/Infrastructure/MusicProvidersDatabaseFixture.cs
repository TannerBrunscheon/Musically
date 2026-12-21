using Dapper;
using Npgsql;

namespace Musically.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class MusicProvidersCollection : ICollectionFixture<MusicProvidersDatabaseFixture>
{
    public const string Name = "MusicProvidersCollection";
}

public sealed class MusicProvidersDatabaseFixture : IAsyncLifetime
{
    private const string SchemaName = "test_music_providers";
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
                // Ignore concurrent extension creation from sibling test fixtures.
            }

            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
            await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
        {
            SearchPath = $"{SchemaName},public"
        };
        DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
        await TestMigrationRunner.ApplyMigrationFilesAsync(
            schemaConn,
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
            "V12__tracks_release_year.sql");
    }

    public Task ResetTablesAsync() =>
        DataSource is null ? Task.CompletedTask : TestMigrationRunner.TruncateAllTablesAsync(DataSource);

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
}
