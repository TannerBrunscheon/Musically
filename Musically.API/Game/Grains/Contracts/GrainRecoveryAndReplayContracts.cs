using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Serialized event envelope DTO returned by <see cref="IRoomGrain.GetLiveReplaySnapshotAsync"/> for zero-lock replay assembly.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record GrainReplayEnvelopeDto(
    [property: Id(0)] long Seq,
    [property: Id(1)] string RoomCode,
    [property: Id(2)] DateTimeOffset OccurredAtUtc,
    [property: Id(3)] int SchemaVersion,
    [property: Id(4)] string EventType,
    [property: Id(5)] string PayloadJson);

/// <summary>
/// [Layer 3] Snapshot of live room status and buffered <c>RoomEvent</c> stream inside an active grain.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record GrainLiveReplayOutcome(
    [property: Id(0)] bool HasState,
    [property: Id(1)] RoomStatus Status,
    [property: Id(2)] GrainReplayEnvelopeDto[] Envelopes);

/// <summary>
/// [Layer 3] Optional test-only hook notified when a grain attaches or detaches its <see cref="RoomRuntimeState"/>.
/// Never registered in production DI.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoomRuntimeObserver
{
    void OnRoomStateAttached(RoomRuntimeState state);

    void OnRoomStateDetached(string roomCode);
}
