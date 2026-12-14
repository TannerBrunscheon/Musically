using Musically.API.Game;
namespace Musically.API.Persistence.RoomState;

public sealed record ScoreAdjustmentPersistenceRequest(
    string RoomCode,
    string TargetPlayerSessionId,
    Guid TargetPublicPlayerId,
    int GameRoundNumber,
    int DeltaPoints,
    int ResultingRoundScore,
    string? Reason,
    Guid AdjustedByUserId,
    bool UpdateActiveRoundScore,
    bool PersistRoundSummaryScores,
    IReadOnlyList<PlayerScoreSnapshotRecord> AllPlayerScores);
