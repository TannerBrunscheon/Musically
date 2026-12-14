namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Architectural layer tiers for <c>Musically.API.Game.*</c> enforced by <c>EngineArchitectureDagTests</c>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Architectural layer tier enum")]
public enum EngineTier
{
    Kernel = 0,
    Lifecycle = 1,
    Flow = 2,
    Feature = 3,
    Hosting = 4
}

/// <summary>
/// [Layer 0] Documents the architectural layer tier of a <c>Musically.API.Game.*</c> type directly on its declaration.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Architectural layer marker attribute")]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Delegate, Inherited = false)]
public sealed class EngineLayerAttribute(EngineTier tier, string? responsibility = null) : Attribute
{
    public EngineTier Tier { get; } = tier;
    public string? Responsibility { get; } = responsibility;
}
