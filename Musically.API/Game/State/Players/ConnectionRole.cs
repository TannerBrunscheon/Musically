using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Participant role bound to a live connection inside a room (<c>Host</c>, <c>Display</c>, or <c>Player</c>).
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public enum ConnectionRole
{
    Host = 0,
    Display = 1,
    Player = 2
}
