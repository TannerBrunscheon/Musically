namespace Musically.API.Persistence.Music.Connections;

public interface IMusicConnectionStore
{
    Task<UserMusicConnectionRecord?> GetConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default);

    Task UpsertConnectionAsync(
        Guid userId,
        string providerType,
        string externalAccountId,
        string encryptedRefreshToken,
        string scopes,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteConnectionAsync(
        Guid userId,
        string providerType,
        CancellationToken cancellationToken = default);
}
