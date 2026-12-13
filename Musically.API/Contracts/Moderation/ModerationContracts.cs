namespace Musically.API.Contracts;

public sealed record ModerationPlayerDto(
    Guid PlayerId,
    string DisplayName,
    bool IsRegistered,
    bool IsConnected,
    int CurrentSongScore,
    int CurrentRoundScore,
    int TotalScore,
    bool HasSolvedTitle,
    bool HasSolvedArtist,
    IReadOnlyDictionary<int, int> RoundScores);

public sealed record ModerationRosterPageDto(
    string RoomCode,
    int CurrentGameRoundNumber,
    ScoringMode ScoringMode,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    IReadOnlyList<ModerationPlayerDto> Players);
