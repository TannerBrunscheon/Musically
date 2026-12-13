using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.API.Persistence.Rooms;

public sealed record RoomMusicSourceMetadata(
    string ProviderType,
    string? ExternalPlaylistId,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    int SongsPerRound = 1,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    string? DisplayTokenHash = null,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);
