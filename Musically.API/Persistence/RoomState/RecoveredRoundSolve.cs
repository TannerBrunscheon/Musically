using Musically.API.Contracts;

namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredRoundSolve(
    Guid RoundId,
    string PlayerSessionId,
    Guid? UserId,
    int PointsAwarded,
    int SolveTimeMs,
    DateTimeOffset CreatedAtUtc,
    string SolveTarget = RevealTargetWire.Title);
