using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Mutable plan state for one Game Round (may bind its own music provider/playlist and capped song count).
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class RoomRoundPlanState
{
    public required int GameRoundNumber { get; set; }
    public string ProviderType { get; set; } = "local";
    public string? ExternalPlaylistId { get; set; }
    public string? PlaylistName { get; set; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; set; }
    public List<Guid> QueuedTrackIds { get; set; } = [];
    public int ConfiguredSongsCount { get; set; } = 1;
    public int EffectiveSongsCount { get; set; } = 1;
    public bool IsCappedToPlaylist { get; set; }
    public int PlayedSongsCount { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsThemeRound { get; set; }
    public string? SecretThemeAnswer { get; set; }
    public ThemeRevealTiming? ThemeRevealTimingOverride { get; set; }
    public ThemeRewardType? ThemeRewardTypeOverride { get; set; }
    public int? SongDurationSecondsOverride { get; set; }

    public static RoomRoundPlanState FromSpec(RoomRoundPlanSpec spec) => new()
    {
        GameRoundNumber = spec.GameRoundNumber,
        ProviderType = spec.ProviderType,
        ExternalPlaylistId = spec.ExternalPlaylistId,
        PlaylistName = spec.PlaylistName,
        ConfiguredSongsCount = spec.ConfiguredSongsCount,
        EffectiveSongsCount = spec.EffectiveSongsCount,
        IsCappedToPlaylist = spec.IsCappedToPlaylist,
        PlaylistTrackIds = spec.PlaylistTrackIds is not null ? [.. spec.PlaylistTrackIds] : null,
        QueuedTrackIds = spec.QueuedTrackIds is not null ? [.. spec.QueuedTrackIds] : [],
        IsThemeRound = spec.IsThemeRound,
        SecretThemeAnswer = spec.SecretThemeAnswer,
        ThemeRevealTimingOverride = spec.ThemeRevealTimingOverride,
        ThemeRewardTypeOverride = spec.ThemeRewardTypeOverride,
        SongDurationSecondsOverride = spec.SongDurationSecondsOverride
    };

    public RoomRoundPlanSpec ToSpec() => new(
        GameRoundNumber,
        ProviderType,
        ExternalPlaylistId,
        PlaylistName,
        ConfiguredSongsCount,
        EffectiveSongsCount,
        IsCappedToPlaylist,
        PlaylistTrackIds,
        QueuedTrackIds.Count > 0 ? [.. QueuedTrackIds] : null,
        IsThemeRound,
        SecretThemeAnswer,
        ThemeRevealTimingOverride,
        ThemeRewardTypeOverride,
        SongDurationSecondsOverride);

    public RoomRoundPlanDto ToDto() => new(
        GameRoundNumber,
        ProviderType,
        ExternalPlaylistId,
        PlaylistName,
        ConfiguredSongsCount,
        EffectiveSongsCount,
        IsCappedToPlaylist,
        PlayedSongsCount,
        IsCompleted,
        IsThemeRound,
        SecretThemeAnswer,
        ThemeRevealTimingOverride,
        ThemeRewardTypeOverride,
        SongDurationSecondsOverride);
}
