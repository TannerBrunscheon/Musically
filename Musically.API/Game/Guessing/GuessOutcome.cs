using Musically.API.Contracts;

namespace Musically.API.Game.Guessing;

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
