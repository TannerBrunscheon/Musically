using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 4] Represents a no-op tick evaluation when the room has no pending gameplay transition.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain 250ms tick no-op outcome")]
public sealed record NoTickAction;

/// <summary>
/// [Layer 4] Represents a tick decision to auto-pause an active round after host disconnect or heartbeat timeout.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain 250ms tick auto-pause outcome")]
public sealed record PauseRoundTickAction(Guid RoundId, int ElapsedMs, int LastKnownOffsetMs);

/// <summary>
/// [Layer 4] Represents a tick decision carrying newly unlocked reveal characters to broadcast.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain 250ms tick character reveal outcome")]
public sealed record RevealCharactersTickAction(Guid RoundId, List<CharRevealDto> Reveals);

/// <summary>
/// [Layer 4] Discriminated union representing the mutually exclusive transition produced by a 250ms room tick.
/// </summary>
[EngineLayer(EngineTier.Hosting, "Grain 250ms tick discriminated outcome union")]
public union RoomTickOutcome(
    NoTickAction,
    PauseRoundTickAction,
    RevealCharactersTickAction,
    EndRoundTickAction);
