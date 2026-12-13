using System.Diagnostics.CodeAnalysis;

namespace Musically.API.Music;

/// <summary>
/// Registry resolving registered <see cref="IMusicProvider"/> adapters by <see cref="IMusicProvider.ProviderType"/>.
/// </summary>
public sealed class MusicProviderRegistry : IMusicProviderRegistry
{
    private readonly Dictionary<string, IMusicProvider> _providers = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<IMusicProvider> _orderedProviders;

    public MusicProviderRegistry(IEnumerable<IMusicProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        List<IMusicProvider> ordered = [];
        foreach (IMusicProvider provider in providers)
        {
            string normalized = NormalizeProviderType(provider.ProviderType);
            if (_providers.TryAdd(normalized, provider))
            {
                ordered.Add(provider);
            }
        }

        _orderedProviders = ordered;
    }

    public IReadOnlyCollection<IMusicProvider> GetAllProviders() => _orderedProviders;

    public string NormalizeProviderType(string? providerType) =>
        string.IsNullOrWhiteSpace(providerType) ? "local" : providerType.Trim().ToLowerInvariant();

    public bool TryGetProvider(string? providerType, [NotNullWhen(true)] out IMusicProvider? provider)
    {
        string normalized = NormalizeProviderType(providerType);
        return _providers.TryGetValue(normalized, out provider);
    }

    public IMusicProvider GetRequiredProvider(string? providerType)
    {
        string normalized = NormalizeProviderType(providerType);
        if (_providers.TryGetValue(normalized, out IMusicProvider? provider))
        {
            return provider;
        }

        throw new InvalidOperationException($"Music provider '{normalized}' is not registered.");
    }

    public async Task<IReadOnlyList<MusicProviderDescriptor>> GetProviderDescriptorsAsync(
        Guid? callerUserId,
        CancellationToken cancellationToken = default)
    {
        List<MusicProviderDescriptor> descriptors = new(_orderedProviders.Count);
        foreach (IMusicProvider provider in _orderedProviders)
        {
            bool connected = !provider.RequiresUserConnection ||
                (callerUserId.HasValue && await provider.IsConnectedAsync(callerUserId.Value, cancellationToken));

            descriptors.Add(new MusicProviderDescriptor(
                provider.ProviderType,
                provider.DisplayName,
                provider.RequiresUserConnection,
                provider.IsConfigured,
                connected));
        }

        return descriptors;
    }
}
