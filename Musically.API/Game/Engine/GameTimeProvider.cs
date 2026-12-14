namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Game-engine wall-clock adapter isolating controllable game clocks from Orleans' internal silo membership clock.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class GameTimeProvider(TimeProvider? inner = null)
{
    private readonly TimeProvider _inner = inner ?? TimeProvider.System;

    public DateTimeOffset GetUtcNow() => _inner.GetUtcNow();
}
