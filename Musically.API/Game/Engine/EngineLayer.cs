namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Architectural layer tiers (<c>0..3</c>) for <c>Musically.API.Game.*</c> enforced by <c>EngineArchitectureDagTests</c>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Architectural layer tier enum")]
public enum EngineTier
{
    Kernel = 0,
    Shared = 1,
    Feature = 2,
    Host = 3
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
