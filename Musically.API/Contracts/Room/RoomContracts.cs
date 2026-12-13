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

public sealed record CreateRoomResultDto(
    string RoomCode,
    string HostToken,
    string? DisplayToken = null);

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
