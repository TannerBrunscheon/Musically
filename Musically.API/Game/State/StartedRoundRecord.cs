using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Immutable metadata describing a newly started song challenge ready to activate in a room grain.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record StartedRoundRecord(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] string RoomCode,
    [property: Id(2)] int RoundNumber,
    [property: Id(3)] int TotalRounds,
    [property: Id(4)] int RevealSeed,
    [property: Id(5)] string MaskedInitial,
    [property: Id(6)] SelectedTrack Track,
    [property: Id(7)] int GameRoundNumber = 0,
    [property: Id(8)] int SongNumber = 0,
    [property: Id(9)] int EffectiveSongsInRound = 1);
