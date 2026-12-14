using Musically.API.Game;
namespace Musically.API.Persistence.RoomState;

public sealed record KickPlayerPersistenceRequest(
    string RoomCode,
    string TargetPlayerSessionId,
    Guid TargetPublicPlayerId,
    Guid? TargetUserId,
    string TargetDisplayName,
    Guid KickedByUserId,
    string? Reason,
    IReadOnlyList<int> RecomputedCompletedRounds,
    IReadOnlyList<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> RemainingRoundSnapshots,
    IReadOnlyList<(string PlayerSessionId, int TotalScore)> RemainingTotalScores);
