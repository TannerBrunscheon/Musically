using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Causal event recorded when room options are updated.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomOptionsUpdatedEvent(
    ScoringMode ScoringMode,
    bool EndSongEarlyEnabled,
    bool AutoAdvanceEnabled,
    int SummaryDurationMs,
    int ScoreboardRevealIntervalMs,
    bool ResetAutoAdvancing,
    bool ResetSummaryHoldTimer);

/// <summary>
/// [Layer 0] Causal event recorded when the host adjusts a player's score.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record ScoreAdjustedEvent(
    Guid TargetPublicPlayerId,
    string TargetPlayerSessionId,
    int GameRoundNumber,
    int DeltaPoints,
    int NextRoundScore,
    bool IsActiveRound,
    bool PersistRoundSummaryScores,
    string? Reason,
    Guid HostUserId);

/// <summary>
/// [Layer 0] Causal event recorded when a player is kicked from the room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerKickedEvent(
    string TargetPlayerSessionId,
    Guid TargetPublicPlayerId,
    Guid? TargetUserId,
    string TargetDisplayName,
    string? Reason,
    Guid HostUserId);

/// <summary>
/// [Layer 0] Causal event recorded when a round's upcoming song queue is updated.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundQueueUpdatedEvent(
    int GameRoundNumber,
    IReadOnlyList<Guid> QueuedTrackIds,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    IReadOnlyList<SelectedTrack>? AdditionalTracks = null);

/// <summary>
/// [Layer 0] Causal event recorded when a round's playlist binding changes.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundPlaylistUpdatedEvent(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    IReadOnlyList<Guid> PlaylistTrackIds,
    IReadOnlyList<Guid> QueuedTrackIds,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    IReadOnlyList<SelectedTrack> ResolvedTracks);

/// <summary>
/// [Layer 0] Causal event recorded when shrinking a round's queue completes the active round summary.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record QueueShrunkSummaryCompletedEvent(
    int GameRoundNumber,
    RoomStatus NextStatus);
