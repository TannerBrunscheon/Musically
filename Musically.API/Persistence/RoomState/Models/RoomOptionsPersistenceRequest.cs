using Musically.API.Contracts;

namespace Musically.API.Persistence.RoomState;

public sealed record RoomOptionsPersistenceRequest(
    string RoomCode,
    ScoringMode ScoringMode,
    bool EndSongEarlyEnabled,
    bool AutoAdvanceEnabled,
    int SummaryDurationMs,
    int ScoreboardRevealIntervalMs);
