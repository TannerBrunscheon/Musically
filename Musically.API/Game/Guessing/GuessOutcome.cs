using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Guessing;

/// <summary>
/// [Layer 2] Outcome emitted when a player guess matches an unsolved title or artist target.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record GuessAcceptedOutcome(
    RevealTarget Target,
    int PointsAwarded,
    int TotalScore,
    int RankInRound,
    Guid PublicPlayerId,
    string DisplayName,
    int SolveTimeMs,
    bool FullySolved);

/// <summary>
/// [Layer 2] Outcome emitted when a player guess misses or violates cooldown/state guards.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record GuessRejectedOutcome(string Reason, int CooldownRemainingMs = 0);

/// <summary>
/// [Layer 2] Discriminated union representing the authoritative evaluation of a player guess.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public union GuessOutcome(GuessAcceptedOutcome, GuessRejectedOutcome);
