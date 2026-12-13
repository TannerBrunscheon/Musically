using Musically.API.Persistence.RoomState;

namespace Musically.API.Game;

/// <summary>
/// Immutable configuration for a single played song challenge within a Round.
/// </summary>
public sealed record RoomRoundConfig(
    Guid RoundId,
    int RoundNumber,
    Guid TrackId,
    string ProviderType,
    string PlaybackUri,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs,
    int RevealSeed,
    string InitialTitleMask,
    string InitialArtistMask,
    CombinedRevealSchedule Schedule,
    int GameRoundNumber = 1,
    int SongNumber = 1);
