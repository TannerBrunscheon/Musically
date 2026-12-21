using Dapper;
using Npgsql;

namespace Musically.Tests.Infrastructure;

internal static class TestMigrationRunner
{
    public static string ResolveRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
    }

    public static async Task ApplyAllMigrationsAsync(
        NpgsqlConnection connection,
        int minVersion = 2)
    {
        string repoRoot = ResolveRepoRoot();
        string migrationsDir = Path.Combine(repoRoot, "Musically.Database", "migrations");

        string[] migrationFileNames = Directory
            .GetFiles(migrationsDir, "V*__*.sql")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Select(name => (Name: name, Version: ParseMigrationVersion(name)))
            .Where(item => item.Version >= minVersion)
            .OrderBy(item => item.Version)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => item.Name)
            .ToArray();

        await ApplyMigrationFilesAsync(connection, migrationFileNames);
    }

    private static int ParseMigrationVersion(string fileName)
    {
        int sepIndex = fileName.IndexOf("__", StringComparison.Ordinal);
        if (sepIndex > 1 && int.TryParse(fileName.AsSpan(1, sepIndex - 1), out int version))
        {
            return version;
        }

        return -1;
    }

    public static async Task ApplyMigrationFilesAsync(
        NpgsqlConnection connection,
        params string[] migrationFileNames)
    {
        string repoRoot = ResolveRepoRoot();
        string migrationsDir = Path.Combine(repoRoot, "Musically.Database", "migrations");

        foreach (string fileName in migrationFileNames)
        {
            string sql = await File.ReadAllTextAsync(Path.Combine(migrationsDir, fileName));
            await using NpgsqlCommand cmd = new(sql, connection);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public static Task TruncateAllTablesAsync(NpgsqlDataSource dataSource) =>
        TruncateTablesAsync(dataSource);

    private static async Task TruncateTablesAsync(NpgsqlDataSource dataSource)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;");
    }
}
