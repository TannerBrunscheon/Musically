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

public sealed record CharRevealDto(int Index, char Char);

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

public sealed record RoomSyncSnapshotDto(
    string RoomCode,
    RoomStatus Status,
    int RoundNumber,
    int TotalRounds,
    Guid? CurrentRoundId,
    string? CurrentMask,
    int ElapsedMs,
    int DurationMs,
    bool HasSolvedCurrentRound,
    int CallerTotalScore,
    string? HostPlaybackProvider,
    string? HostPlaybackUri,
    int? HostStartOffsetMs,
    int? HostLastKnownAudioOffsetMs,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

/// <summary>
/// Strongly-typed SignalR client callback contract for GameHub.
/// </summary>
public interface IGameClient
{
    // Host-only commands
    Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs);
    Task PlayerSolvedNotification(Guid playerId, string displayName, int pointsAwarded, int totalScore, int solveTimeMs);
    Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers);

    // Shared Host + Player delta events
    Task RoundStarted(Guid roundId, int roundNumber, int totalRounds, string initialMask, int durationMs);
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundPaused(Guid roundId, int elapsedMs);
    Task RoundResumed(Guid roundId, int elapsedMs);
    Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard);
    Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard);

    // Caller-specific responses
    Task GuessAccepted(Guid roundId, int pointsAwarded, int totalScore, int rankInRound);
    Task GuessRejected(Guid roundId, string reason, int cooldownMs);
    Task FullStateSync(RoomSyncSnapshotDto snapshot);
}
