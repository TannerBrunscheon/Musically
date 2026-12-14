namespace Musically.API.Game.Engine;

/// <summary>
/// Architectural layer tiers for <c>Musically.API.Game.*</c> enforced by <c>EngineArchitectureDagTests</c>.
/// </summary>
public enum EngineTier
{
    Kernel = 0,
    Lifecycle = 1,
    Flow = 2,
    Feature = 3,
    Hosting = 4
}

/// <summary>
/// Documents the architectural layer tier of a <c>Musically.API.Game.*</c> type directly on its declaration.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct, Inherited = false)]
public sealed class EngineLayerAttribute(EngineTier tier, string? responsibility = null) : Attribute
{
    public EngineTier Tier { get; } = tier;
    public string? Responsibility { get; } = responsibility;
}
