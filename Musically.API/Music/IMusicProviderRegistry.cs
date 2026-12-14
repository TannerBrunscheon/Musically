using System.Diagnostics.CodeAnalysis;

namespace Musically.API.Music;

public interface IMusicProviderRegistry
{
    IReadOnlyCollection<IMusicProvider> GetAllProviders();

    bool TryGetProvider(string? providerType, [NotNullWhen(true)] out IMusicProvider? provider);

    IMusicProvider GetRequiredProvider(string? providerType);

    Task<IReadOnlyList<MusicProviderDescriptor>> GetProviderDescriptorsAsync(
        Guid? callerUserId,
        CancellationToken cancellationToken = default);

    string NormalizeProviderType(string? providerType);
}
