using Musically.API.Contracts;
using Musically.API.Contracts.Replay;

namespace Musically.API.Game.Replay;

public sealed record ReplayRoomNotFound;

public sealed record ReplayRoomNotFinished(RoomStatus Status);

public sealed record ReplayDataUnavailable;

public union RoomReplayLookupOutcome(
    GameTapeReplayDto,
    ReplayRoomNotFound,
    ReplayRoomNotFinished,
    ReplayDataUnavailable);
