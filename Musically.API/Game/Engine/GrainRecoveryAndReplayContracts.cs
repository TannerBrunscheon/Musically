using Musically.API.Contracts;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Serialized event envelope DTO returned by <see cref="IRoomGrain.GetLiveReplaySnapshotAsync"/> for zero-lock replay assembly.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record GrainReplayEnvelopeDto(
    [property: Id(0)] long Seq,
    [property: Id(1)] string RoomCode,
    [property: Id(2)] DateTimeOffset OccurredAtUtc,
    [property: Id(3)] int SchemaVersion,
    [property: Id(4)] string EventType,
    [property: Id(5)] string PayloadJson);

/// <summary>
/// [Layer 0] Snapshot of live room status and buffered <c>RoomEvent</c> stream inside an active grain.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record GrainLiveReplayOutcome(
    [property: Id(0)] bool HasState,
    [property: Id(1)] RoomStatus Status,
    [property: Id(2)] GrainReplayEnvelopeDto[] Envelopes);

/// <summary>
/// [Layer 0] Optional test-only hook notified when a grain attaches or detaches its <see cref="RoomRuntimeState"/>.
/// Never registered in production DI.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public interface IRoomRuntimeObserver
{
    void OnRoomStateAttached(RoomRuntimeState state);

    void OnRoomStateDetached(string roomCode);
}
