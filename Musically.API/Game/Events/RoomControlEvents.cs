using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

public sealed record RoomOptionsUpdatedEvent(
    ScoringMode ScoringMode,
    bool EndSongEarlyEnabled,
    bool AutoAdvanceEnabled,
    int SummaryDurationMs,
    int ScoreboardRevealIntervalMs,
    bool ResetAutoAdvancing,
    bool ResetSummaryHoldTimer);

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

public sealed record PlayerKickedEvent(
    string TargetPlayerSessionId,
    Guid TargetPublicPlayerId,
    Guid? TargetUserId,
    string TargetDisplayName,
    string? Reason,
    Guid HostUserId);

public sealed record RoundQueueUpdatedEvent(
    int GameRoundNumber,
    IReadOnlyList<Guid> QueuedTrackIds,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    IReadOnlyList<SelectedTrack>? AdditionalTracks = null);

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

public sealed record QueueShrunkSummaryCompletedEvent(
    int GameRoundNumber,
    RoomStatus NextStatus);
