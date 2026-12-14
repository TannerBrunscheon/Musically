using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Flow;

/// <summary>
/// [Layer 2] Pure flow transition result emitted when a song round completes into summary or finished state.
/// </summary>
[EngineLayer(EngineTier.Flow)]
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
