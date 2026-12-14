using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recovered individual solve record hydrated during abandoned-room recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RecoveredRoundSolve(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] string PlayerSessionId,
    [property: Id(2)] Guid? UserId,
    [property: Id(3)] int PointsAwarded,
    [property: Id(4)] int SolveTimeMs,
    [property: Id(5)] DateTimeOffset CreatedAtUtc,
    [property: Id(6)] string SolveTarget = RevealTargetWire.Title);
