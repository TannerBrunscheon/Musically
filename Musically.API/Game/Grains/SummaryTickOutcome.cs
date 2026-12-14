using Musically.API.Game.Engine;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Represents a summary tick decision to keep waiting until summary hold or host availability completes.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain summary auto-advance defer outcome")]
public sealed record DeferSummaryAction;

/// <summary>
/// [Layer 4] Represents a summary tick decision to finish the game after the final round summary hold expires.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain summary auto-advance finish-game outcome")]
public sealed record FinishGameSummaryAction(Guid HostUserId);

/// <summary>
/// [Layer 4] Represents a summary tick decision to start the next song or round automatically.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain summary auto-advance next-round outcome")]
public sealed record AdvanceRoundSummaryAction(Guid HostUserId);

/// <summary>
/// [Layer 4] Discriminated union representing the transition decision on a SongSummary / RoundSummary auto-advance tick.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain summary auto-advance discriminated outcome union")]
public union SummaryTickOutcome(
    DeferSummaryAction,
    FinishGameSummaryAction,
    AdvanceRoundSummaryAction);
