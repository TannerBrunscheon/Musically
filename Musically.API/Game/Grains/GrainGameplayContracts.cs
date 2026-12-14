using Musically.API.Game.Engine;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Outcome returned by <see cref="IRoomGrain.RunTickStepAsync"/> so external auto-advance DB/provider
/// resolution can run outside the grain's single-threaded turn loop.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record GrainTickStepResult(
    [property: Id(0)] bool RequiresAutoAdvanceStart,
    [property: Id(1)] Guid AutoAdvanceHostUserId = default,
    [property: Id(2)] StartRoundPreparation? AutoAdvancePrep = null);
