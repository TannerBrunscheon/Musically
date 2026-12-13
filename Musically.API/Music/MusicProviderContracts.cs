using System.Diagnostics.CodeAnalysis;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Music;

public sealed record CatalogTrackRecord(
    Guid TrackId,
    string ProviderType,
    string? ExternalTrackId,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string? AudioUrl,
    int StartOffsetMs,
    int DurationMs,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

public sealed record ResolvedMusicTrack(
    Guid TrackId,
    string ProviderType,
    string? ExternalTrackId,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string? AudioUrl,
    string PlaybackUri,
    int StartOffsetMs,
    int DurationMs)
{
    public SelectedTrack ToSelectedTrack() =>
        new(
            TrackId,
            RawTitle,
            CleanTitle,
            ArtistName,
            AlbumArtUrl,
            ProviderType,
            PlaybackUri,
            StartOffsetMs,
            DurationMs);
}

public sealed record ResolvedPlayback(
    string ProviderType,
    string PlaybackUri,
    int StartOffsetMs,
    int DurationMs);

public sealed record MusicProviderDescriptor(
    string ProviderType,
    string DisplayName,
    bool RequiresUserConnection,
    bool Configured,
    bool Connected);

public sealed record SpotifyPlaylistSummary(
    string Id,
    string Name,
    int TrackCount,
    string? ImageUrl,
    string? OwnerName);

public sealed record PlaylistResolutionSuccess(IReadOnlyList<ResolvedMusicTrack> Tracks);

public sealed record PlaylistProviderNotConfigured(string ProviderType, string Message);

public sealed record PlaylistUserConnectionRequired(string ProviderType, string Message);

public sealed record PlaylistNotFoundOrInvalid(string ProviderType, string Message);

public sealed record PlaylistProviderError(string ProviderType, string ErrorCode, string Message);

public union ResolvePlaylistOutcome(
    PlaylistResolutionSuccess,
    PlaylistProviderNotConfigured,
    PlaylistUserConnectionRequired,
    PlaylistNotFoundOrInvalid,
    PlaylistProviderError);

public sealed record PlaybackResolutionSuccess(ResolvedPlayback Playback);

public sealed record PlaybackUnavailable(string ProviderType, string Reason);

public union ResolvePlaybackOutcome(PlaybackResolutionSuccess, PlaybackUnavailable);

public sealed record SpotifyConnectInvalidReturnUrl(string Message);

public sealed record SpotifyConnectNotConfigured(string Message);

public sealed record SpotifyConnectRedirect(string AuthorizationUrl, string Nonce = "");

public union SpotifyConnectOutcome(
    SpotifyConnectInvalidReturnUrl,
    SpotifyConnectNotConfigured,
    SpotifyConnectRedirect);

public sealed record SpotifyCallbackSuccess(string ReturnUrl);

public sealed record SpotifyCallbackDenied(string ReturnUrl, string Error);

public sealed record SpotifyCallbackUpstreamError(string ReturnUrl, string ErrorCode);

public sealed record SpotifyCallbackInvalidState(string Message);

public sealed record SpotifyCallbackNotConfigured(string Message);

public union SpotifyCallbackOutcome(
    SpotifyCallbackSuccess,
    SpotifyCallbackDenied,
    SpotifyCallbackUpstreamError,
    SpotifyCallbackInvalidState,
    SpotifyCallbackNotConfigured);

public sealed record SpotifyTokenSuccess(string AccessToken, DateTimeOffset ExpiresAtUtc);

public sealed record SpotifyTokenNotConfigured(string Message);

public sealed record SpotifyTokenNotConnected(string Message);

public sealed record SpotifyTokenRefreshFailed(string Message);

public union SpotifyTokenOutcome(
    SpotifyTokenSuccess,
    SpotifyTokenNotConfigured,
    SpotifyTokenNotConnected,
    SpotifyTokenRefreshFailed);

public sealed record SpotifyPlaylistsSuccess(IReadOnlyList<SpotifyPlaylistSummary> Playlists);

public sealed record SpotifyPlaylistsNotConfigured(string Message);

public sealed record SpotifyPlaylistsNotConnected(string Message);

public sealed record SpotifyPlaylistsUpstreamError(string Message);

public union SpotifyPlaylistsOutcome(
    SpotifyPlaylistsSuccess,
    SpotifyPlaylistsNotConfigured,
    SpotifyPlaylistsNotConnected,
    SpotifyPlaylistsUpstreamError);

/// <summary>
/// Pluggable backend music provider abstraction decoupled from SignalR hubs and the room tick loop.
/// </summary>
public interface IMusicProvider
{
    string ProviderType { get; }
    string DisplayName { get; }
    bool RequiresUserConnection { get; }
    bool IsConfigured { get; }

    Task<bool> IsConnectedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(!RequiresUserConnection);

    Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
        Guid hostUserId,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default);

    Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
        SelectedTrack track,
        CancellationToken cancellationToken = default);
}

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
