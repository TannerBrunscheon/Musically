using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Raffles;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Serializable snapshot of the active round configuration inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRoundConfigSnapshot(
    Guid RoundId,
    int RoundNumber,
    Guid TrackId,
    string ProviderType,
    string PlaybackUri,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs,
    int RevealSeed,
    int GameRoundNumber,
    int SongNumber,
    int? ReleaseYear = null);

/// <summary>
/// [Layer 0] Serializable snapshot of a room player inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomPlayerSnapshot(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int TotalScore,
    int CurrentRoundScore,
    int CurrentSongScore,
    int? LastSongPoints,
    bool IsConnected,
    DateTimeOffset LastSeenUtc,
    Dictionary<int, int> RoundScoresByRound,
    Guid? TeamId = null,
    Dictionary<int, int>? ThemeBonusByRound = null);

/// <summary>
/// [Layer 0] Serializable snapshot of a configured game round plan inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRoundPlanSnapshot(
    RoomRoundPlanSpec Spec,
    int PlayedSongsCount,
    bool IsCompleted);

/// <summary>
/// [Layer 0] Serializable checkpoint capturing complete room state at a sequence cursor for fast recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRuntimeSnapshot(
    string RoomCode,
    Guid HostUserId,
    string HostName,
    string HostTokenHash,
    string? DisplayTokenHash,
    int TotalRounds,
    int SongsPerRound,
    RoomOptionsDto Options,
    string ProviderType,
    string? ExternalPlaylistId,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    DateTimeOffset CreatedAtUtc,
    RoomStatus Status,
    int CurrentRoundNumber,
    int CurrentGameRoundNumber,
    int CurrentSongNumber,
    RoomRoundConfigSnapshot? CurrentRound,
    SummaryDetailsDto? LastSummaryDetails,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? PausedAtUtc,
    long PausedDurationMs,
    long DriftAdjustmentMs,
    int LastKnownAudioOffsetMs,
    DateTimeOffset? LastHostHeartbeatUtc,
    DateTimeOffset? HostDisconnectedAtUtc,
    DateTimeOffset LastHeartbeatPersistedUtc,
    bool RoundEndDispatched,
    DateTimeOffset? RoundSummaryEnteredAtUtc,
    bool ScoreboardRevealCompleted,
    DateTimeOffset? ScoreboardRevealCompletedAtUtc,
    int[] RevealedTitleIndices,
    int[] RevealedArtistIndices,
    RoomPlayerSnapshot[] Players,
    RoundSolveRecord[] SolvedTitlePlayers,
    RoundSolveRecord[] SolvedArtistPlayers,
    Dictionary<string, DateTimeOffset> WrongGuessLastAttemptUtc,
    string[] KickedSessionIds,
    Guid[] KickedUserIds,
    RoomRoundPlanSnapshot[] RoundPlans,
    SelectedTrack[] TrackMetadata,
    DateTimeOffset? LastActivityUtc = null,
    int SongsPlayed = 0,
    DateTimeOffset? LastHostConnectionLostUtc = null,
    Dictionary<string, int>? GuessAttemptsBySessionId = null,
    string[]? PassedSessionIds = null,
    int? RevealedStepIndex = null,
    int? TotalRevealSteps = null,
    DateTimeOffset? LastRevealStepAdvancedAtUtc = null,
    bool? ShowJoinQrOverlay = null,
    RoomRaffleSnapshot? Raffles = null,
    MatchEventSettingsDto? MatchSettings = null,
    RoomTeamSnapshot[]? Teams = null,
    RoomThemeSnapshot? Theme = null,
    Guid? LeagueId = null,
    string? LeagueName = null,
    bool CountsTowardStandings = true,
    long QueueRevision = 0)
{
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// [Layer 0] Backward-compatible snapshot of an ephemeral room team and its per-song/round scores.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Serializable room team snapshot")]
public sealed record RoomTeamSnapshot(
    Guid TeamId,
    string Name,
    string TeamCode,
    DateTimeOffset CreatedAtUtc,
    Dictionary<string, int> SongScoresByKey,
    Dictionary<int, int> RoundAdjustmentsByRound,
    Dictionary<int, int> RoundTotalsByRound,
    Dictionary<int, int>? ThemeBonusByRound = null);

/// <summary>
/// [Layer 0] Backward-compatible snapshot of Theme Round FIFO guesses and closed round flags.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Serializable room Theme Round snapshot")]
public sealed record RoomThemeGuessSnapshot(
    Guid GuessId,
    int GameRoundNumber,
    int SongNumber,
    string PlayerSessionId,
    Guid PlayerId,
    string DisplayName,
    Guid? TeamId,
    string? TeamName,
    string GuessText,
    DateTimeOffset SubmittedAtUtc,
    bool IsWinner,
    int BonusPointsAwarded,
    int RaffleTicketsAwarded,
    int[] MintedTicketNumbers);

[EngineLayer(EngineTier.Kernel, "Serializable room Theme Round state snapshot")]
public sealed record RoomThemeSnapshot(
    RoomThemeGuessSnapshot[] Guesses,
    Dictionary<int, bool> GuessesClosedByRound);

/// <summary>
/// [Layer 0] Backward-compatible snapshot of event-sourced drink raffle tickets, exclusions, and active draw.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Serializable room raffle snapshot")]
public sealed record RoomRaffleSnapshot(
    RaffleTicketEntry[] Tickets,
    int NextTicketNumber,
    Guid[] ExcludedPlayerIds,
    Guid[] ExcludedTeamIds,
    string[] MintedSongKeys,
    RaffleActiveDrawState? ActiveDraw);
