using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recovered room state record hydrated during abandoned-room recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RecoveredRoomRecord(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] Guid HostUserId,
    [property: Id(2)] string HostName,
    [property: Id(3)] string HostTokenHash,
    [property: Id(4)] RoomStatus Status,
    [property: Id(5)] int CurrentRoundNumber,
    [property: Id(6)] int TotalRounds,
    [property: Id(7)] string OwnerInstanceId,
    [property: Id(8)] DateTimeOffset HeartbeatUtc,
    [property: Id(9)] RecoveredRoundRecord? CurrentRound,
    [property: Id(10)] IReadOnlyList<RecoveredRoomPlayer> Players,
    [property: Id(11)] IReadOnlyList<RecoveredRoundSolve> CurrentRoundSolves,
    [property: Id(12)] string ProviderType = "local",
    [property: Id(13)] string? ExternalPlaylistId = null,
    [property: Id(14)] IReadOnlyList<Guid>? PlaylistTrackIds = null,
    [property: Id(15)] int SongsPerRound = 1,
    [property: Id(16)] ScoringMode ScoringMode = ScoringMode.Absolute,
    [property: Id(17)] int CurrentGameRoundNumber = 0,
    [property: Id(18)] int CurrentSongNumber = 0,
    [property: Id(19)] IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    [property: Id(20)] IReadOnlyList<RecoveredRoundPlayerScore>? RoundPlayerScores = null,
    [property: Id(21)] string? DisplayTokenHash = null,
    [property: Id(22)] IReadOnlyList<RecoveredKickedPlayer>? KickedPlayers = null,
    [property: Id(23)] bool EndSongEarlyEnabled = true,
    [property: Id(24)] bool AutoAdvanceEnabled = false,
    [property: Id(25)] int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    [property: Id(26)] int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);
