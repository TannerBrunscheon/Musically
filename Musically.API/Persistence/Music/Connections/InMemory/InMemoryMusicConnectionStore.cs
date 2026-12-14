using System.Collections.Concurrent;
using Musically.API.Persistence.Shared;

namespace Musically.API.Persistence.Music.Connections.InMemory;

/// <summary>
/// In-memory connection store fallback active only when PostgreSQL is not configured.
/// </summary>
public sealed class InMemoryMusicConnectionStore : IMusicConnectionStore
{
    private readonly ConcurrentDictionary<(Guid UserId, string ProviderType), UserMusicConnectionRecord> _connections = new();

    public Task<UserMusicConnectionRecord?> GetConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        _connections.TryGetValue((userId, normalized), out UserMusicConnectionRecord? record);
        return Task.FromResult(record);
    }

    public Task UpsertConnectionAsync(
        Guid userId,
        string providerType,
        string externalAccountId,
        string encryptedRefreshToken,
        string scopes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedRefreshToken);

        UserMusicConnectionRecord record = new(
            userId,
            normalized,
            externalAccountId.Trim(),
            encryptedRefreshToken,
            scopes?.Trim() ?? string.Empty,
            DateTimeOffset.UtcNow);

        _connections[(userId, normalized)] = record;
        return Task.CompletedTask;
    }

    public Task<bool> DeleteConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = RoomInputGuards.NormalizeRequiredProviderType(providerType);
        return Task.FromResult(_connections.TryRemove((userId, normalized), out _));
    }
}
