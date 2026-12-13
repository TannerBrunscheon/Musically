using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredRoomRecord(
    string RoomCode,
    Guid HostUserId,
    string HostName,
    string HostTokenHash,
    RoomStatus Status,
    int CurrentRoundNumber,
    int TotalRounds,
    string OwnerInstanceId,
    DateTimeOffset HeartbeatUtc,
    RecoveredRoundRecord? CurrentRound,
    IReadOnlyList<RecoveredRoomPlayer> Players,
    IReadOnlyList<RecoveredRoundSolve> CurrentRoundSolves,
    string ProviderType = "local",
    string? ExternalPlaylistId = null,
    IReadOnlyList<Guid>? PlaylistTrackIds = null,
    int SongsPerRound = 1,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    int CurrentGameRoundNumber = 0,
    int CurrentSongNumber = 0,
    IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    IReadOnlyList<RecoveredRoundPlayerScore>? RoundPlayerScores = null,
    string? DisplayTokenHash = null,
    IReadOnlyList<RecoveredKickedPlayer>? KickedPlayers = null,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);
