namespace Musically.API.Game.Engine;

public sealed record ConnectionBinding(
    string RoomCode,
    ConnectionRole Role,
    string? PlayerSessionId);
