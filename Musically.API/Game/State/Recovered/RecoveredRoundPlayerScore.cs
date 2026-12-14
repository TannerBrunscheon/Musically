using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recovered per-round score record hydrated during abandoned-room recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RecoveredRoundPlayerScore(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] string PlayerSessionId,
    [property: Id(2)] int RoundScore,
    [property: Id(3)] int GamePointsAwarded);
