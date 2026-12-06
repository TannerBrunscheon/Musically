namespace Musically.API.Contracts;

public enum RoomStatus
{
    Lobby = 0,
    Buffering = 1,
    Playing = 2,
    Paused = 3,
    RoundSummary = 4,
    Finished = 5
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

public sealed record CreateRoomResultDto(string RoomCode, string HostToken);

public sealed record RoomPlayersPageDto(
    string RoomCode,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    IReadOnlyList<PlayerSummaryDto> Players);

public sealed record RoomSyncSnapshotDto(
    string RoomCode,
    RoomStatus Status,
    int RoundNumber,
    int TotalRounds,
    Guid? CurrentRoundId,
    string? CurrentTitleMask,
    string? CurrentArtistMask,
    int ElapsedMs,
    int DurationMs,
    bool HasSolvedTitle,
    bool HasSolvedArtist,
    int CallerTotalScore,
    string? HostPlaybackProvider,
    string? HostPlaybackUri,
    int? HostStartOffsetMs,
    int? HostLastKnownAudioOffsetMs,
    IReadOnlyList<PlayerSummaryDto> TopPlayers)
{
    public bool HasSolvedCurrentRound => HasSolvedTitle && HasSolvedArtist;
    public string? CurrentMask => CurrentTitleMask;
}

/// <summary>
/// Strongly-typed SignalR client callback contract for GameHub.
/// </summary>
public interface IGameClient
{
    // Host-only commands
    Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs);
    Task PlayerSolvedNotification(
        Guid playerId,
        string displayName,
        string target,
        int pointsAwarded,
        int totalScore,
        int solveTimeMs,
        bool fullySolved);
    Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers);

    // Shared Host + Player delta events
    Task RoundStarted(
        Guid roundId,
        int roundNumber,
        int totalRounds,
        string initialTitleMask,
        string initialArtistMask,
        int durationMs);
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundPaused(Guid roundId, int elapsedMs);
    Task RoundResumed(Guid roundId, int elapsedMs);
    Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard);
    Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard);

    // Caller-specific responses
    Task GuessAccepted(
        Guid roundId,
        string target,
        int pointsAwarded,
        int totalScore,
        int rankInRound,
        bool fullySolved);
    Task GuessRejected(Guid roundId, string reason, int cooldownMs);
    Task FullStateSync(RoomSyncSnapshotDto snapshot);
}
