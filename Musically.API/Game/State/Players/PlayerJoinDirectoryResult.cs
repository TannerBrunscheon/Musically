using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Slim directory join payload returned by membership stores carrying only the caller identity
/// and directory counters consumed by single-authority grain hydration.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record PlayerJoinDirectoryResult(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] Guid CallerPublicPlayerId,
    [property: Id(2)] int CallerTotalScore,
    [property: Id(3)] int ActivePlayerCount);
