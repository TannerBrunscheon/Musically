namespace Musically.API.Contracts;

/// <summary>
/// Controls how Round scores roll up into Overall Game score.
/// </summary>
public enum ScoringMode
{
    Absolute = 0,
    Relative = 1
}

/// <summary>
/// Identifies the summary stage represented by dual scoreboards.
/// </summary>
public enum SummaryKind
{
    Song = 0,
    Round = 1,
    Game = 2
}

/// <summary>
/// Identifies which answer target a character reveal or solve belongs to.
/// </summary>
public enum RevealTarget
{
    Title = 0,
    Artist = 1
}

public static class RevealTargetWire
{
    public const string Title = "title";
    public const string Artist = "artist";

    public static string ToWire(this RevealTarget target) =>
        target == RevealTarget.Artist ? Artist : Title;

    public static RevealTarget FromWire(string? value) =>
        string.Equals(value?.Trim(), Artist, StringComparison.OrdinalIgnoreCase)
            ? RevealTarget.Artist
            : RevealTarget.Title;
}

public sealed record CharRevealDto(int Index, char Char, RevealTarget Target = RevealTarget.Title);

/// <summary>
/// Public leaderboard / roster player representation. Never includes secret playerSessionId.
/// </summary>
public sealed record PlayerSummaryDto(
    Guid PlayerId,
    string DisplayName,
    int TotalScore,
    int? LastRoundPoints,
    bool IsRegistered);

/// <summary>
/// Compact (&lt; 4 KB) dual-scoreboard summary preview pushed on SongSummary, RoundSummary, and Finished.
/// </summary>
public sealed record SummaryDetailsDto(
    Guid RoundId,
    SummaryKind SummaryKind,
    RoomStatus Status,
    int GameRoundNumber,
    int TotalGameRounds,
    int SongNumber,
    int EffectiveSongsInRound,
    string? RoundPlaylistName,
    ScoringMode ScoringMode,
    string SongTitle,
    string SongArtist,
    string? AlbumArtUrl,
    string PrimaryTitle,
    string SecondaryTitle,
    int TotalPlayerCount,
    IReadOnlyList<PlayerSummaryDto> PrimaryTop,
    IReadOnlyList<PlayerSummaryDto> SecondaryTop);

/// <summary>
/// Full uncapped dual scoreboards returned directly to Caller on GetRoomScoreboards (never crossing PostgreSignalR).
/// </summary>
public sealed record RoomScoreboardsDto(
    string RoomCode,
    SummaryKind SummaryKind,
    int GameRoundNumber,
    int TotalGameRounds,
    int SongNumber,
    int EffectiveSongsInRound,
    ScoringMode ScoringMode,
    string PrimaryTitle,
    string SecondaryTitle,
    IReadOnlyList<PlayerSummaryDto> PrimaryLeaderboard,
    IReadOnlyList<PlayerSummaryDto> SecondaryLeaderboard);
