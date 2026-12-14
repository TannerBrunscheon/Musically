using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recorded solve metadata for the current song challenge.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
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
