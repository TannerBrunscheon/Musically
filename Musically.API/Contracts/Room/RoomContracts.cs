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

[GenerateSerializer]
public sealed record CreateRoomResultDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] string HostToken,
    [property: Id(2)] string? DisplayToken = null);

/// <summary>
/// Summary of a Host's open recoverable room surfaced on `/host` load.
/// </summary>
[GenerateSerializer]
public sealed record ActiveHostRoomDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] RoomStatus Status,
    [property: Id(2)] bool HasLiveConnection);

/// <summary>
/// Private active-song metadata delivered exclusively to the Host Admin Console (never Players or Stage).
/// </summary>
[GenerateSerializer]
public sealed record HostActiveSongDto(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] string CleanTitle,
    [property: Id(2)] string RawTitle,
    [property: Id(3)] string ArtistName,
    [property: Id(4)] string? AlbumArtUrl,
    [property: Id(5)] string ProviderType,
    [property: Id(6)] int GameRoundNumber,
    [property: Id(7)] int SongNumber,
    [property: Id(8)] int EffectiveSongsInRound,
    [property: Id(9)] int? ReleaseYear = null);

/// <summary>
/// Private upcoming-song preview delivered exclusively to the Host Admin Console (never Players or Stage).
/// </summary>
[GenerateSerializer]
public sealed record HostUpNextSongDto(
    [property: Id(0)] Guid TrackId,
    [property: Id(1)] string CleanTitle,
    [property: Id(2)] string ArtistName,
    [property: Id(3)] string? AlbumArtUrl,
    [property: Id(4)] int? ReleaseYear,
    [property: Id(5)] string ProviderType,
    [property: Id(6)] int GameRoundNumber,
    [property: Id(7)] int SongNumber,
    [property: Id(8)] bool IsNextRound);

/// <summary>
/// Compact hierarchy progress metadata broadcast alongside RoundStarted.
/// </summary>
[GenerateSerializer]
public sealed record SongContextDto(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] int GameRoundNumber,
    [property: Id(2)] int TotalGameRounds,
    [property: Id(3)] int SongNumber,
    [property: Id(4)] int EffectiveSongsInRound,
    [property: Id(5)] string? RoundPlaylistName,
    [property: Id(6)] ScoringMode ScoringMode);

[GenerateSerializer]
public sealed record RoomPlayersPageDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] int TotalCount,
    [property: Id(2)] int Page,
    [property: Id(3)] int PageSize,
    [property: Id(4)] int TotalPages,
    [property: Id(5)] IReadOnlyList<PlayerSummaryDto> Players);

[GenerateSerializer]
public sealed record RoomSyncSnapshotDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] RoomStatus Status,
    [property: Id(2)] int RoundNumber,
    [property: Id(3)] int TotalRounds,
    [property: Id(4)] Guid? CurrentRoundId,
    [property: Id(5)] string? CurrentTitleMask,
    [property: Id(6)] string? CurrentArtistMask,
    [property: Id(7)] int ElapsedMs,
    [property: Id(8)] int DurationMs,
    [property: Id(9)] bool HasSolvedTitle,
    [property: Id(10)] bool HasSolvedArtist,
    [property: Id(11)] int CallerTotalScore,
    [property: Id(12)] string? HostPlaybackProvider,
    [property: Id(13)] string? HostPlaybackUri,
    [property: Id(14)] int? HostStartOffsetMs,
    [property: Id(15)] int? HostLastKnownAudioOffsetMs,
    [property: Id(16)] IReadOnlyList<PlayerSummaryDto> TopPlayers,
    [property: Id(17)] int GameRoundNumber = 0,
    [property: Id(18)] int SongsPerRound = 1,
    [property: Id(19)] int SongNumber = 0,
    [property: Id(20)] int EffectiveSongsInRound = 1,
    [property: Id(21)] string? RoundPlaylistName = null,
    [property: Id(22)] ScoringMode ScoringMode = ScoringMode.Absolute,
    [property: Id(23)] int CallerRoundScore = 0,
    [property: Id(24)] int CallerSongScore = 0,
    [property: Id(25)] IReadOnlyList<RoomRoundPlanDto>? RoundPlans = null,
    [property: Id(26)] SummaryDetailsDto? SummaryDetails = null,
    [property: Id(27)] HostActiveSongDto? HostActiveSong = null,
    [property: Id(28)] bool ScoreboardRevealCompleted = false,
    [property: Id(29)] RoomOptionsDto? RoomOptions = null,
    [property: Id(30)] int RevealedStepIndex = 0,
    [property: Id(31)] int TotalRevealSteps = 0,
    [property: Id(32)] bool ShowJoinQrOverlay = false,
    [property: Id(33)] int DisplayConnectionCount = 0,
    [property: Id(34)] HostUpNextSongDto? HostUpNextSong = null,
    [property: Id(35)] RaffleDrawPublicDto? ActiveRaffleDraw = null,
    [property: Id(36)] IReadOnlyList<RaffleTicketDto>? CallerRaffleTickets = null,
    [property: Id(37)] MatchEventSettingsDto? MatchSettings = null,
    [property: Id(38)] IReadOnlyList<RoomTeamDto>? Teams = null,
    [property: Id(39)] Guid? CallerTeamId = null,
    [property: Id(40)] RoundThemeStateDto? RoundTheme = null,
    [property: Id(41)] Guid? LeagueId = null,
    [property: Id(42)] string? LeagueName = null,
    [property: Id(43)] bool CountsTowardStandings = true);
