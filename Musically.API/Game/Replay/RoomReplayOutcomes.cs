using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Replay;

/// <summary>
/// [Layer 2] Replay lookup outcome when the requested room code does not exist.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record ReplayRoomNotFound;

/// <summary>
/// [Layer 2] Replay lookup outcome when the room is still active and not yet finished.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record ReplayRoomNotFinished(RoomStatus Status);

/// <summary>
/// [Layer 2] Replay lookup outcome when a finished room predates event-log replay persistence.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record ReplayDataUnavailable;

/// <summary>
/// [Layer 2] Discriminated union representing finished-room replay lookup results.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public union RoomReplayLookupOutcome(
    GameTapeReplayDto,
    ReplayRoomNotFound,
    ReplayRoomNotFinished,
    ReplayDataUnavailable);
