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
        await TestMigrationRunner.ApplyAllMigrationsAsync(schemaConn);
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
