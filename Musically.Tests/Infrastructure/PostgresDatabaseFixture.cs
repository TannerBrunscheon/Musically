using System.Security.Claims;
using Npgsql;

namespace Musically.Tests.Infrastructure;

public sealed class PostgresDatabaseFixture : IAsyncLifetime
{
    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        DataSource = new NpgsqlDataSourceBuilder(connectionString).Build();

        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        await using (NpgsqlCommand lockCmd = new("SELECT pg_advisory_lock(72638411);", conn))
        {
            await lockCmd.ExecuteNonQueryAsync();
        }

        try
        {
            bool alreadyMigrated = await TableExistsAsync(conn, "room_players");
            if (!alreadyMigrated)
            {
                try
                {
                    await TestMigrationRunner.ApplyMigrationFilesAsync(conn, "V1__bootstrap.sql");
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
                {
                    // Another parallel test fixture initialized pgcrypto concurrently.
                }

                await TestMigrationRunner.ApplyMigrationFilesAsync(conn, "V2__core_game_tables.sql");
            }

            await TestMigrationRunner.ApplyAllMigrationsAsync(conn, minVersion: 3);
        }
        finally
        {
            await using NpgsqlCommand unlockCmd = new("SELECT pg_advisory_unlock(72638411);", conn);
            await unlockCmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection conn, string tableName)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = @TableName
            );
            """;
        await using NpgsqlCommand cmd = new(sql, conn);
        cmd.Parameters.AddWithValue("TableName", tableName);
        object? result = await cmd.ExecuteScalarAsync();
        return result is true;
    }

    public static ClaimsPrincipal BuildOidcPrincipal(string subject, string email, string name) =>
        new(new ClaimsIdentity(
        [
            new Claim("sub", subject),
            new Claim("email", email),
            new Claim("email_verified", "true"),
            new Claim("name", name)
        ],
        "oidc"));
}
