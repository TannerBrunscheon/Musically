using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Configured music source and materialized song queue specification for a single Game Round.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RoomRoundPlanSpec(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] string ProviderType,
    [property: Id(2)] string? ExternalPlaylistId,
    [property: Id(3)] string? PlaylistName,
    [property: Id(4)] int ConfiguredSongsCount,
    [property: Id(5)] int EffectiveSongsCount,
    [property: Id(6)] bool IsCappedToPlaylist,
    [property: Id(7)] IReadOnlyList<Guid>? PlaylistTrackIds,
    [property: Id(8)] IReadOnlyList<Guid>? QueuedTrackIds = null,
    [property: Id(9)] bool IsThemeRound = false,
    [property: Id(10)] string? SecretThemeAnswer = null,
    [property: Id(11)] ThemeRevealTiming? ThemeRevealTimingOverride = null,
    [property: Id(12)] ThemeRewardType? ThemeRewardTypeOverride = null,
    [property: Id(13)] int? SongDurationSecondsOverride = null);
