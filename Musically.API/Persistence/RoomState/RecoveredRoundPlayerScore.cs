namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredRoundPlayerScore(
    int GameRoundNumber,
    string PlayerSessionId,
    int RoundScore,
    int GamePointsAwarded);
