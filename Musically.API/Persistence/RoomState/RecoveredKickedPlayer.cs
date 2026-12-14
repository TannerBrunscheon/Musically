namespace Musically.API.Persistence.RoomState;

[GenerateSerializer]
public sealed record RecoveredKickedPlayer(
    [property: Id(0)] string PlayerSessionId,
    [property: Id(1)] Guid PublicPlayerId,
    [property: Id(2)] Guid? UserId);
