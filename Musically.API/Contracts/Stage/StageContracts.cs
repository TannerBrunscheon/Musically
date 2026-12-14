namespace Musically.API.Contracts;

[GenerateSerializer]
public sealed record DisplayTokenResultDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] string DisplayToken);
