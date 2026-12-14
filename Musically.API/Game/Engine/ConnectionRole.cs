namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] SignalR connection role within a room (Host, Display, or Player).
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public enum ConnectionRole
{
    Host = 0,
    Display = 1,
    Player = 2
}
