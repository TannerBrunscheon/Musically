using Musically.API.Game.Engine;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Orleans-serializable metadata identifying the next round/song and track constraints prepared inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Shared)]
[GenerateSerializer]
public sealed record StartRoundPreparation(
    [property: Id(0)] int NextRoundNumber,
    [property: Id(1)] int NextGameRoundNumber,
    [property: Id(2)] int NextSongNumber,
    [property: Id(3)] string ProviderType,
    [property: Id(4)] IReadOnlyCollection<Guid>? AllowedTrackIds,
    [property: Id(5)] Guid? PreferredTrackId,
    [property: Id(6)] long StartGeneration = 0);
