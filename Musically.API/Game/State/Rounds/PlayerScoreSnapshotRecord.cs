using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Point-in-time per-player score snapshot used when persisting completed round or adjusted standings.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record PlayerScoreSnapshotRecord(
    [property: Id(0)] string PlayerSessionId,
    [property: Id(1)] int CurrentSongScore,
    [property: Id(2)] int CurrentRoundScore,
    [property: Id(3)] int LastSongPoints,
    [property: Id(4)] int TotalScore,
    [property: Id(5)] int GamePointsAwarded);
