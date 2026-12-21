namespace Musically.API.Music.Spotify;

public sealed record SpotifyPlaylistSummary(
    string Id,
    string Name,
    int TrackCount,
    string? ImageUrl,
    string? OwnerName);
