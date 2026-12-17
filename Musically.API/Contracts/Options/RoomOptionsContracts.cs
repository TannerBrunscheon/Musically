namespace Musically.API.Contracts;

/// <summary>
/// Extensible room rules &amp; live pacing settings synchronized across Host, Stage, and DB recovery.
/// </summary>
[GenerateSerializer]
public sealed record RoomOptionsDto(
    [property: Id(0)] ScoringMode ScoringMode = ScoringMode.Absolute,
    [property: Id(1)] bool EndSongEarlyEnabled = true,
    [property: Id(2)] bool AutoAdvanceEnabled = false,
    [property: Id(3)] int SummaryDurationMs = 10000,
    [property: Id(4)] int ScoreboardRevealIntervalMs = 1500);

/// <summary>
/// Partial-update payload for Host room/round option mutations (`null` fields preserve current value).
/// </summary>
[GenerateSerializer]
public sealed record UpdateRoomOptionsInputDto(
    [property: Id(0)] ScoringMode? ScoringMode = null,
    [property: Id(1)] bool? EndSongEarlyEnabled = null,
    [property: Id(2)] bool? AutoAdvanceEnabled = null,
    [property: Id(3)] int? SummaryDurationMs = null,
    [property: Id(4)] int? ScoreboardRevealIntervalMs = null);
