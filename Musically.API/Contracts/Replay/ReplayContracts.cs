namespace Musically.API.Contracts.Replay;

/// <summary>
/// Event kinds emitted along a reconstructed public-safe Game Tape Replay timeline.
/// </summary>
public enum GameTapeEventKind
{
    RoundStarted = 0,
    PlaybackStarted = 1,
    CharRevealed = 2,
    PartSolved = 3,
    PlaybackPaused = 4,
    PlaybackResumed = 5,
    PlaybackDriftAdjusted = 6,
    ScoreAdjusted = 7,
    PlayerKicked = 8,
    RoundCompleted = 9,
    GameFinished = 10
}

/// <summary>
/// Single chronological event marker on a finished room's Game Tape Replay timeline.
/// Never carries secret playerSessionId, email, userId, host/display tokens, or playbackUri.
/// </summary>
public sealed record GameTapeEventDto(
    long Sequence,
    int ReplayOffsetMs,
    DateTimeOffset OccurredAtUtc,
    GameTapeEventKind Kind,
    Guid? RoundId = null,
    int? GameRoundNumber = null,
    int? SongNumber = null,
    int? SongElapsedMs = null,
    CharRevealDto? Reveal = null,
    Guid? PlayerId = null,
    string? PlayerDisplayName = null,
    RevealTarget? SolveTarget = null,
    int? SolveTimeMs = null,
    int? PointsAwarded = null,
    int? RankInRound = null,
    RoomStatus? NextStatus = null,
    string? Reason = null,
    IReadOnlyList<PlayerSummaryDto>? Leaderboard = null);

/// <summary>
/// Per-song metadata and initial masks for one played round segment within a finished Game Tape Replay.
/// </summary>
public sealed record GameTapeRoundDto(
    Guid RoundId,
    int RoundNumber,
    int GameRoundNumber,
    int SongNumber,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int DurationMs,
    string InitialTitleMask,
    string InitialArtistMask,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? PlaybackStartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    int StartReplayOffsetMs,
    int EndReplayOffsetMs,
    IReadOnlyList<PlayerSummaryDto> EndOfRoundLeaderboard);

/// <summary>
/// Complete public-safe Game Tape Replay payload returned by <c>GET /api/rooms/{roomCode}/replay</c>.
/// </summary>
public sealed record GameTapeReplayDto(
    string RoomCode,
    RoomStatus Status,
    ScoringMode ScoringMode,
    int TotalGameRounds,
    int PlayedSongsCount,
    int TotalReplayDurationMs,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? FinishedAtUtc,
    IReadOnlyList<PlayerSummaryDto> FinalLeaderboard,
    IReadOnlyList<GameTapeRoundDto> Rounds,
    IReadOnlyList<GameTapeEventDto> Events);
