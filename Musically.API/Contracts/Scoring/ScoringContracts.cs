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

[GenerateSerializer]
public sealed record CharRevealDto(
    [property: Id(0)] int Index,
    [property: Id(1)] char Char,
    [property: Id(2)] RevealTarget Target = RevealTarget.Title);

/// <summary>
/// Public leaderboard / roster player representation. Never includes secret playerSessionId.
/// </summary>
[GenerateSerializer]
public sealed record PlayerSummaryDto(
    [property: Id(0)] Guid PlayerId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] int TotalScore,
    [property: Id(3)] int? LastSongPoints,
    [property: Id(4)] bool IsRegistered,
    [property: Id(5)] bool IsTeam = false,
    [property: Id(6)] string? TeamCode = null,
    [property: Id(7)] IReadOnlyList<PlayerSummaryDto>? TeamMembers = null);

/// <summary>
/// Compact (&lt; 4 KB) dual-scoreboard summary preview pushed on SongSummary, RoundSummary, and Finished.
/// </summary>
[GenerateSerializer]
public sealed record SummaryDetailsDto(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] SummaryKind SummaryKind,
    [property: Id(2)] RoomStatus Status,
    [property: Id(3)] int GameRoundNumber,
    [property: Id(4)] int TotalGameRounds,
    [property: Id(5)] int SongNumber,
    [property: Id(6)] int EffectiveSongsInRound,
    [property: Id(7)] string? RoundPlaylistName,
    [property: Id(8)] ScoringMode ScoringMode,
    [property: Id(9)] string SongTitle,
    [property: Id(10)] string SongArtist,
    [property: Id(11)] string? AlbumArtUrl,
    [property: Id(12)] string PrimaryTitle,
    [property: Id(13)] string SecondaryTitle,
    [property: Id(14)] int TotalPlayerCount,
    [property: Id(15)] IReadOnlyList<PlayerSummaryDto> PrimaryTop,
    [property: Id(16)] IReadOnlyList<PlayerSummaryDto> SecondaryTop);

/// <summary>
/// Full uncapped dual scoreboards returned directly to Caller on GetRoomScoreboards (never crossing PostgreSignalR).
/// </summary>
[GenerateSerializer]
public sealed record RoomScoreboardsDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] SummaryKind SummaryKind,
    [property: Id(2)] int GameRoundNumber,
    [property: Id(3)] int TotalGameRounds,
    [property: Id(4)] int SongNumber,
    [property: Id(5)] int EffectiveSongsInRound,
    [property: Id(6)] ScoringMode ScoringMode,
    [property: Id(7)] string PrimaryTitle,
    [property: Id(8)] string SecondaryTitle,
    [property: Id(9)] IReadOnlyList<PlayerSummaryDto> PrimaryLeaderboard,
    [property: Id(10)] IReadOnlyList<PlayerSummaryDto> SecondaryLeaderboard);
