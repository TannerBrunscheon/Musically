namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Immutable local transport connection binding (<c>connectionId -&gt; RoomCode, Role, PlayerSessionId</c>).
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record ConnectionBinding(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] ConnectionRole Role,
    [property: Id(2)] string? PlayerSessionId);
