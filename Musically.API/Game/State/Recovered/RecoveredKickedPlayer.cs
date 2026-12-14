using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recovered blocklist entry for a kicked player hydrated during room recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RecoveredKickedPlayer(
    [property: Id(0)] string PlayerSessionId,
    [property: Id(1)] Guid PublicPlayerId,
    [property: Id(2)] Guid? UserId);
