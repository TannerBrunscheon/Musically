namespace Musically.API.Game;

/// <summary>
/// Recorded solve metadata for the current song challenge.
/// </summary>
public sealed record RoundSolveRecord(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int SolveTimeMs,
    int PointsAwarded,
    int AuthoritativeTotalScore,
    int RankInRound,
    DateTimeOffset SolvedAtUtc);
