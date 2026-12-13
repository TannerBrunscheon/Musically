using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game;

public sealed record GuessAcceptedOutcome(
    RevealTarget Target,
    int PointsAwarded,
    int TotalScore,
    int RankInRound,
    Guid PublicPlayerId,
    string DisplayName,
    int SolveTimeMs,
    bool FullySolved);

public sealed record GuessRejectedOutcome(string Reason, int CooldownRemainingMs = 0);

/// <summary>
/// Discriminated union representing the authoritative evaluation of a player guess.
/// </summary>
public union GuessOutcome(GuessAcceptedOutcome, GuessRejectedOutcome);

public sealed record NoTickAction;

public sealed record PauseRoundTickAction(Guid RoundId, int ElapsedMs, int LastKnownOffsetMs);

public sealed record RevealCharactersTickAction(Guid RoundId, List<CharRevealDto> Reveals);

public sealed record EndRoundTickAction(
    Guid RoundId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    SummaryDetailsDto Summary,
    bool IsGameFinished,
    int TotalRounds,
    IReadOnlyList<PlayerScoreSnapshotRecord>? PlayerSnapshots = null,
    IReadOnlyList<PlayerSummaryDto>? RoundLeaderboardTop15 = null);

/// <summary>
/// Discriminated union representing the mutually exclusive transition produced by a 250ms room tick.
/// </summary>
public union RoomTickOutcome(
    NoTickAction,
    PauseRoundTickAction,
    RevealCharactersTickAction,
    EndRoundTickAction);

public sealed record DeferSummaryAction;

public sealed record FinishGameSummaryAction(Guid HostUserId);

public sealed record AdvanceRoundSummaryAction(Guid HostUserId);

/// <summary>
/// Discriminated union representing the transition decision on a SongSummary / RoundSummary auto-advance tick.
/// </summary>
public union SummaryTickOutcome(
    DeferSummaryAction,
    FinishGameSummaryAction,
    AdvanceRoundSummaryAction);
