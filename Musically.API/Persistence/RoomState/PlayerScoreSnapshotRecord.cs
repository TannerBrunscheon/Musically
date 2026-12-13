namespace Musically.API.Persistence.RoomState;

public sealed record PlayerScoreSnapshotRecord(
    string PlayerSessionId,
    int CurrentSongScore,
    int CurrentRoundScore,
    int LastSongPoints,
    int TotalScore,
    int GamePointsAwarded);
