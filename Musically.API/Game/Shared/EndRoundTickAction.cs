using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Shared outcome payload emitted when a song round completes into summary or finished state.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record EndRoundTickAction(
    Guid RoundId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    SummaryDetailsDto Summary,
    bool IsGameFinished,
    int TotalRounds,
    IReadOnlyList<PlayerScoreSnapshotRecord>? PlayerSnapshots = null,
    IReadOnlyList<Musically.API.Game.Events.MintedRaffleTicketRecord>? MintedRaffleTickets = null);
