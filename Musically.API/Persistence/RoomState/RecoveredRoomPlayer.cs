namespace Musically.API.Persistence.RoomState;

[GenerateSerializer]
public sealed record RecoveredRoomPlayer(
    [property: Id(0)] string PlayerSessionId,
    [property: Id(1)] Guid PublicPlayerId,
    [property: Id(2)] Guid? UserId,
    [property: Id(3)] string DisplayName,
    [property: Id(4)] int TotalScore,
    [property: Id(5)] bool IsConnected,
    [property: Id(6)] DateTimeOffset LastSeenUtc,
    [property: Id(7)] int CurrentRoundScore = 0,
    [property: Id(8)] int CurrentSongScore = 0,
    [property: Id(9)] int LastSongPoints = 0);
