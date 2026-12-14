using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Immutable configuration for a single played song challenge within a Round.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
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
