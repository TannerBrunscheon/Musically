using Musically.API.Game;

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
    DateTimeOffset CreatedAtUtc,
    int? ReleaseYear = null);

[GenerateSerializer]
public sealed record ResolvedMusicTrack(
    [property: Id(0)] Guid TrackId,
    [property: Id(1)] string ProviderType,
    [property: Id(2)] string? ExternalTrackId,
    [property: Id(3)] string RawTitle,
    [property: Id(4)] string CleanTitle,
    [property: Id(5)] string ArtistName,
    [property: Id(6)] string? AlbumArtUrl,
    [property: Id(7)] string? AudioUrl,
    [property: Id(8)] string PlaybackUri,
    [property: Id(9)] int StartOffsetMs,
    [property: Id(10)] int DurationMs,
    [property: Id(11)] int? ReleaseYear = null)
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
            DurationMs,
            ReleaseYear);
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
