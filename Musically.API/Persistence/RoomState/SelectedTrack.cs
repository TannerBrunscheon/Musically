namespace Musically.API.Persistence.RoomState;

public sealed record SelectedTrack(
    Guid TrackId,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string ProviderType,
    string PlaybackUri,
    int StartOffsetMs,
    int DurationMs);
