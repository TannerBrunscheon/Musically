using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Ordered, timestamped envelope wrapping a causal <see cref="RoomEvent"/> payload for replay and persistence.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomEventEnvelope(
    long Seq,
    string RoomCode,
    DateTimeOffset OccurredAtUtc,
    int SchemaVersion,
    RoomEvent Payload)
{
    public const int CurrentSchemaVersion = 1;
}
