namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredRoomPlayer(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int TotalScore,
    bool IsConnected,
    DateTimeOffset LastSeenUtc,
    int CurrentRoundScore = 0,
    int CurrentSongScore = 0,
    int LastSongPoints = 0);
