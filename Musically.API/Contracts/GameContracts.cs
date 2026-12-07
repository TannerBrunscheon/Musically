namespace Musically.API.Contracts;

public enum RoomStatus
{
    Lobby = 0,
    Buffering = 1,
    Playing = 2,
    Paused = 3,
    RoundSummary = 4,
    Finished = 5,
    SongSummary = 6
}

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

public sealed record CreateRoomResultDto(
    string RoomCode,
    string HostToken,
    string? DisplayToken = null);

public sealed record DisplayTokenResultDto(
    string RoomCode,
    string DisplayToken);

/// <summary>
/// Extensible room rules &amp; live pacing settings synchronized across Host, Stage, and DB recovery.
/// </summary>
public sealed record RoomOptionsDto(
    ScoringMode ScoringMode = ScoringMode.Absolute,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = 5000,
    int ScoreboardRevealIntervalMs = 1500);

/// <summary>
/// Partial-update payload for Host room/round option mutations (`null` fields preserve current value).
/// </summary>
public sealed record UpdateRoomOptionsInputDto(
    ScoringMode? ScoringMode = null,
    bool? EndSongEarlyEnabled = null,
    bool? AutoAdvanceEnabled = null,
    int? SummaryDurationMs = null,
    int? ScoreboardRevealIntervalMs = null);

/// <summary>
/// Private active-song metadata delivered exclusively to the Host Admin Console (never Players or Stage).
/// </summary>
public sealed record HostActiveSongDto(
    Guid RoundId,
    string CleanTitle,
    string RawTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string ProviderType,
    int GameRoundNumber,
    int SongNumber,
    int EffectiveSongsInRound);

public sealed record QueuedSongSlotDto(
    int SongNumber,
    Guid TrackId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string Status);

public sealed record RoundQueueGroupDto(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    bool IsStarted,
    bool IsCompleted,
    IReadOnlyList<QueuedSongSlotDto> Songs,
    int RemainingPoolTracksCount = 0);

public sealed record RoomQueueDto(
    string RoomCode,
    int CurrentGameRoundNumber,
    int CurrentSongNumber,
    IReadOnlyList<RoundQueueGroupDto> Rounds);

public sealed record PlaylistTrackOptionDto(
    Guid TrackId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    bool AlreadyQueuedInRound);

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

/// <summary>
/// Optional per-round playlist and song count configuration supplied by the host on CreateRoom.
/// </summary>
public sealed record RoundConfigInputDto(
    int RoundNumber,
    string ProviderType = "local",
    string? ExternalPlaylistId = null,
    string? PlaylistName = null,
    int? SongsPerRound = null);

/// <summary>
/// Server-resolved round configuration including playlist short-cap status and progress.
/// </summary>
public sealed record RoomRoundPlanDto(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    int PlayedSongsCount,
    bool IsCompleted);

/// <summary>
/// Compact hierarchy progress metadata broadcast alongside RoundStarted.
/// </summary>
public sealed record SongContextDto(
    Guid RoundId,
    int GameRoundNumber,
    int TotalGameRounds,
    int SongNumber,
    int EffectiveSongsInRound,
    string? RoundPlaylistName,
    ScoringMode ScoringMode);

/// <summary>
/// Compact (< 4 KB) dual-scoreboard summary preview pushed on SongSummary, RoundSummary, and Finished.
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
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    int GameRoundNumber = 0,
    int SongsPerRound = 1,
    int SongNumber = 0,
    int EffectiveSongsInRound = 1,
    string? RoundPlaylistName = null,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    int CallerRoundScore = 0,
    int CallerSongScore = 0,
    IReadOnlyList<RoomRoundPlanDto>? RoundPlans = null,
    SummaryDetailsDto? SummaryDetails = null,
    HostActiveSongDto? HostActiveSong = null,
    bool ScoreboardRevealCompleted = false,
    RoomOptionsDto? RoomOptions = null)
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
    Task HostSongMetadataUpdated(HostActiveSongDto song) => Task.CompletedTask;
    Task RoomQueueUpdated(RoomQueueDto queue) => Task.CompletedTask;

    // Shared Host + Stage + Player delta events
    Task RoundStarted(
        Guid roundId,
        int roundNumber,
        int totalRounds,
        string initialTitleMask,
        string initialArtistMask,
        int durationMs);
    Task SongContextUpdated(SongContextDto context) => Task.CompletedTask;
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundPaused(Guid roundId, int elapsedMs);
    Task RoundResumed(Guid roundId, int elapsedMs);
    Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard);
    Task StageSummaryUpdated(SummaryDetailsDto summary) => Task.CompletedTask;
    Task StandingsUpdated(SummaryDetailsDto? summary, IReadOnlyList<PlayerSummaryDto> topPlayers) => Task.CompletedTask;
    Task ScoreboardRevealCompleted() => Task.CompletedTask;
    Task RoomOptionsUpdated(RoomOptionsDto options) => Task.CompletedTask;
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
    Task KickedFromRoom(string roomCode, string reason) => Task.CompletedTask;
    Task DisplayTokenRevoked(string roomCode) => Task.CompletedTask;
}
