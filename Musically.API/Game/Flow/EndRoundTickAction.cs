using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Flow;

public sealed record EndRoundTickAction(
    Guid RoundId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    SummaryDetailsDto Summary,
    bool IsGameFinished,
    int TotalRounds,
    IReadOnlyList<PlayerScoreSnapshotRecord>? PlayerSnapshots = null,
    IReadOnlyList<PlayerSummaryDto>? RoundLeaderboardTop15 = null);
