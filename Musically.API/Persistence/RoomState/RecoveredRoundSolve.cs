using Musically.API.Contracts;

namespace Musically.API.Persistence.RoomState;

[GenerateSerializer]
public sealed record RecoveredRoundSolve(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] string PlayerSessionId,
    [property: Id(2)] Guid? UserId,
    [property: Id(3)] int PointsAwarded,
    [property: Id(4)] int SolveTimeMs,
    [property: Id(5)] DateTimeOffset CreatedAtUtc,
    [property: Id(6)] string SolveTarget = RevealTargetWire.Title);
