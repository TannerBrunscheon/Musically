using Musically.API.Game;
using Musically.API.Contracts;

namespace Musically.API.Persistence.RoomState;

public sealed record CompleteRoundPersistenceOptions(
    RoomStatus NextRoomStatus,
    int GameRoundNumber,
    int SongNumber,
    bool PersistRoundSummaryScores,
    IReadOnlyList<PlayerScoreSnapshotRecord>? PlayerScores = null);
