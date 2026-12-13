namespace Musically.API.Contracts;

/// <summary>
/// Extensible room rules &amp; live pacing settings synchronized across Host, Stage, and DB recovery.
/// </summary>
public sealed record RoomOptionsDto(
    ScoringMode ScoringMode = ScoringMode.Absolute,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = 5000,
    int ScoreboardRevealIntervalMs = 1500);

/// <summary>
/// Partial-update payload for Host room/round option mutations (`null` fields preserve current value).
/// </summary>
public sealed record UpdateRoomOptionsInputDto(
    ScoringMode? ScoringMode = null,
    bool? EndSongEarlyEnabled = null,
    bool? AutoAdvanceEnabled = null,
    int? SummaryDurationMs = null,
    int? ScoreboardRevealIntervalMs = null);
