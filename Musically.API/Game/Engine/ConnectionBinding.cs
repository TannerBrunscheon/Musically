namespace Musically.API.Game.Engine;

[GenerateSerializer]
public sealed record ConnectionBinding(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] ConnectionRole Role,
    [property: Id(2)] string? PlayerSessionId);
