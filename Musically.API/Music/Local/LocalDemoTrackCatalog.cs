using System.Collections.Frozen;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Music.Local;

/// <summary>
/// Canonical metadata and whitelisted media file mapping for the 5 bundled royalty-free demo MP3 tracks.
/// </summary>
public static class LocalDemoTrackCatalog
{
    public static readonly IReadOnlyList<CatalogTrackRecord> Tracks =
    [
        new(
            Guid.Parse("00000000-0000-4000-8000-000000000001"),
            "local",
            "demo-01",
            "Midnight Skyline (Radio Edit)",
            "Midnight Skyline",
            "Sample Quartet",
            null,
            "/media/00000000-0000-4000-8000-000000000001",
            0,
            60000,
            true,
            DateTimeOffset.UnixEpoch,
            ReleaseYear: 2021),
        new(
            Guid.Parse("00000000-0000-4000-8000-000000000002"),
            "local",
            "demo-02",
            "Golden Hour Drive",
            "Golden Hour Drive",
            "The Neon Pines",
            null,
            "/media/00000000-0000-4000-8000-000000000002",
            0,
            60000,
            true,
            DateTimeOffset.UnixEpoch,
            ReleaseYear: 2019),
        new(
            Guid.Parse("00000000-0000-4000-8000-000000000003"),
            "local",
            "demo-03",
            "Electric Harbor - Live",
            "Electric Harbor",
            "harborline",
            null,
            "/media/00000000-0000-4000-8000-000000000003",
            0,
            60000,
            true,
            DateTimeOffset.UnixEpoch,
            ReleaseYear: 2022),
        new(
            Guid.Parse("00000000-0000-4000-8000-000000000004"),
            "local",
            "demo-04",
            "Paper Lanterns",
            "Paper Lanterns",
            "glass & cedar",
            null,
            "/media/00000000-0000-4000-8000-000000000004",
            0,
            60000,
            true,
            DateTimeOffset.UnixEpoch,
            ReleaseYear: 2020),
        new(
            Guid.Parse("00000000-0000-4000-8000-000000000005"),
            "local",
            "demo-05",
            "Starlight Boulevard (2024 Remaster)",
            "Starlight Boulevard",
            "Echo Valley",
            null,
            "/media/00000000-0000-4000-8000-000000000005",
            0,
            60000,
            true,
            DateTimeOffset.UnixEpoch,
            ReleaseYear: 2024)
    ];

    public static readonly IReadOnlyList<SelectedTrack> SelectedTracks =
        Tracks.Select(t => new SelectedTrack(
            t.TrackId,
            t.RawTitle,
            t.CleanTitle,
            t.ArtistName,
            t.AlbumArtUrl,
            t.ProviderType,
            t.AudioUrl ?? $"/media/{t.TrackId:D}",
            t.StartOffsetMs,
            t.DurationMs,
            t.ReleaseYear)).ToArray();

    private static readonly FrozenDictionary<Guid, string> MediaFileMap =
        Tracks.ToFrozenDictionary(t => t.TrackId, t => $"{t.TrackId:D}.mp3");

    public static bool TryGetMediaFileName(Guid trackId, out string fileName) =>
        MediaFileMap.TryGetValue(trackId, out fileName!);
}
