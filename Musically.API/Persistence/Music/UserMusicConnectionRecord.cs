namespace Musically.API.Persistence.Music;

public sealed record UserMusicConnectionRecord(
    Guid UserId,
    string ProviderType,
    string ExternalAccountId,
    string EncryptedRefreshToken,
    string Scopes,
    DateTimeOffset UpdatedAtUtc);
