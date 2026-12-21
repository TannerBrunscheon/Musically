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

        await TestMigrationRunner.ApplyMigrationFilesAsync(
            conn,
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
