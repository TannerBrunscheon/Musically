using Dapper;
using Musically.API.Persistence.Shared;
using Npgsql;

namespace Musically.API.Persistence.Music.Connections.Postgres;

/// <summary>
/// PostgreSQL store for encrypted Host OAuth connections in <c>user_music_connections</c>.
/// </summary>
public sealed class PostgresMusicConnectionStore(NpgsqlDataSource dataSource) : IMusicConnectionStore
{
    private sealed record ConnectionDbRow(
        Guid UserId,
        string ProviderType,
        string ExternalAccountId,
        string EncryptedRefreshToken,
        string Scopes,
        DateTime UpdatedAtUtc);

    public async Task<UserMusicConnectionRecord?> GetConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        const string sql = """
            SELECT
                user_id AS UserId,
                provider_type AS ProviderType,
                external_account_id AS ExternalAccountId,
                encrypted_refresh_token AS EncryptedRefreshToken,
                scopes AS Scopes,
                updated_at_utc AS UpdatedAtUtc
            FROM user_music_connections
            WHERE user_id = @UserId
              AND provider_type = @ProviderType;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        ConnectionDbRow? row = await connection.QuerySingleOrDefaultAsync<ConnectionDbRow>(
            new CommandDefinition(
                sql,
                new { UserId = userId, ProviderType = normalizedProvider },
                cancellationToken: cancellationToken));

        return row is null
            ? null
            : new UserMusicConnectionRecord(
                row.UserId,
                row.ProviderType,
                row.ExternalAccountId,
                row.EncryptedRefreshToken,
                row.Scopes,
                new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc)));
    }

    public async Task UpsertConnectionAsync(
        Guid userId,
        string providerType,
        string externalAccountId,
        string encryptedRefreshToken,
        string scopes,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedRefreshToken);

        const string sql = """
            INSERT INTO user_music_connections (
                user_id,
                provider_type,
                external_account_id,
                encrypted_refresh_token,
                scopes,
                updated_at_utc
            ) VALUES (
                @UserId,
                @ProviderType,
                @ExternalAccountId,
                @EncryptedRefreshToken,
                @Scopes,
                now()
            )
            ON CONFLICT (user_id, provider_type) DO UPDATE
            SET external_account_id = EXCLUDED.external_account_id,
                encrypted_refresh_token = EXCLUDED.encrypted_refresh_token,
                scopes = EXCLUDED.scopes,
                updated_at_utc = now();
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
                    ProviderType = normalizedProvider,
                    ExternalAccountId = externalAccountId.Trim(),
                    EncryptedRefreshToken = encryptedRefreshToken,
                    Scopes = scopes?.Trim() ?? string.Empty
                },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> DeleteConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        const string sql = """
            DELETE FROM user_music_connections
            WHERE user_id = @UserId
              AND provider_type = @ProviderType;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { UserId = userId, ProviderType = normalizedProvider },
                cancellationToken: cancellationToken));

        return affected > 0;
    }
}
