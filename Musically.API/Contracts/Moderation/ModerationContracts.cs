namespace Musically.API.Contracts;

[GenerateSerializer]
public sealed record ModerationPlayerDto(
    [property: Id(0)] Guid PlayerId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] bool IsRegistered,
    [property: Id(3)] bool IsConnected,
    [property: Id(4)] int CurrentSongScore,
    [property: Id(5)] int CurrentRoundScore,
    [property: Id(6)] int TotalScore,
    [property: Id(7)] bool HasSolvedTitle,
    [property: Id(8)] bool HasSolvedArtist,
    [property: Id(9)] IReadOnlyDictionary<int, int> RoundScores);

[GenerateSerializer]
public sealed record ModerationRosterPageDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] int CurrentGameRoundNumber,
    [property: Id(2)] ScoringMode ScoringMode,
    [property: Id(3)] int TotalCount,
    [property: Id(4)] int Page,
    [property: Id(5)] int PageSize,
    [property: Id(6)] int TotalPages,
    [property: Id(7)] IReadOnlyList<ModerationPlayerDto> Players);
