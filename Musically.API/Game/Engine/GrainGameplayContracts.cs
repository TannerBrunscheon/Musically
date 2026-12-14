namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Orleans-serializable metadata identifying the next round/song and track constraints prepared inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record StartRoundPreparation(
    [property: Id(0)] int NextRoundNumber,
    [property: Id(1)] int NextGameRoundNumber,
    [property: Id(2)] int NextSongNumber,
    [property: Id(3)] string ProviderType,
    [property: Id(4)] IReadOnlyCollection<Guid>? AllowedTrackIds,
    [property: Id(5)] Guid? PreferredTrackId);

/// <summary>
/// [Layer 0] Outcome returned by <see cref="IRoomGrain.RunTickStepAsync"/> so external auto-advance DB/provider
/// resolution can run outside the grain's single-threaded turn loop.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record GrainTickStepResult(
    [property: Id(0)] bool RequiresAutoAdvanceStart,
    [property: Id(1)] Guid AutoAdvanceHostUserId = default,
    [property: Id(2)] StartRoundPreparation? AutoAdvancePrep = null);
