namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredKickedPlayer(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId);
