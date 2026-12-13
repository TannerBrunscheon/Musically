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
