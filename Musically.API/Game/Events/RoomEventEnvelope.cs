namespace Musically.API.Game.Events;

/// <summary>
/// Ordered, timestamped envelope wrapping a causal <see cref="RoomEvent"/> payload for replay and persistence.
/// </summary>
public sealed record RoomEventEnvelope(
    long Seq,
    string RoomCode,
    DateTimeOffset OccurredAtUtc,
    int SchemaVersion,
    RoomEvent Payload)
{
    public const int CurrentSchemaVersion = 1;
}
