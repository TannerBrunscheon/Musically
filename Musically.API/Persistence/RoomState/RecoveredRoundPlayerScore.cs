namespace Musically.API.Persistence.RoomState;

[GenerateSerializer]
public sealed record RecoveredRoundPlayerScore(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] string PlayerSessionId,
    [property: Id(2)] int RoundScore,
    [property: Id(3)] int GamePointsAwarded);
