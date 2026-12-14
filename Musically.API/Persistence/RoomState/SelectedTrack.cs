namespace Musically.API.Persistence.RoomState;

[GenerateSerializer]
public sealed record SelectedTrack(
    [property: Id(0)] Guid TrackId,
    [property: Id(1)] string RawTitle,
    [property: Id(2)] string CleanTitle,
    [property: Id(3)] string ArtistName,
    [property: Id(4)] string? AlbumArtUrl,
    [property: Id(5)] string ProviderType,
    [property: Id(6)] string PlaybackUri,
    [property: Id(7)] int StartOffsetMs,
    [property: Id(8)] int DurationMs);
