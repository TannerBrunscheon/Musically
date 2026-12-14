using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.Rooms;

public sealed record CreateRoomHierarchyOptions(
    int SongsPerRound = 1,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs,
    IReadOnlyList<SelectedTrack>? ResolvedTracks = null);
