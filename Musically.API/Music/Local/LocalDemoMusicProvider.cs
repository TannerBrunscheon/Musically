using Musically.API.Game;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Music.Local;

/// <summary>
/// Built-in royalty-free demo MP3 provider (<c>"local"</c>) serving bundled tracks via <c>/media/{trackId}</c>.
/// </summary>
public sealed class LocalDemoMusicProvider(ITrackCatalogService trackCatalog) : IMusicProvider
{
    public const string ProviderId = "local";

    public string ProviderType => ProviderId;
    public string DisplayName => "Built-in Demo Pack";
    public bool RequiresUserConnection => false;
    public bool IsConfigured => true;

    public async Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
        Guid hostUserId,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default)
    {
        _ = hostUserId;
        _ = externalPlaylistId;

        IReadOnlyList<CatalogTrackRecord> activeLocalTracks = await trackCatalog.ListTracksAsync(
            ProviderType,
            isActive: true,
            cancellationToken);

        if (activeLocalTracks.Count == 0)
        {
            return new PlaylistNotFoundOrInvalid(
                ProviderType,
                "No active built-in demo tracks are available.");
        }

        ResolvedMusicTrack[] resolved = activeLocalTracks
            .Select(TrackCatalogHelpers.ToResolvedMusicTrack)
            .ToArray();

        return new PlaylistResolutionSuccess(resolved);
    }

    public Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
        SelectedTrack track,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(track);

        string playbackUri = !string.IsNullOrWhiteSpace(track.PlaybackUri)
            ? track.PlaybackUri.Trim()
            : $"/media/{track.TrackId:D}";

        return Task.FromResult<ResolvePlaybackOutcome>(
            new PlaybackResolutionSuccess(
                new ResolvedPlayback(
                    ProviderType,
                    playbackUri,
                    Math.Max(0, track.StartOffsetMs),
                    Math.Max(1, track.DurationMs))));
    }
}
