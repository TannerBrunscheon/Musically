# Shelf Index: `Musically.API/Contracts`

## Directory Mission
Frozen SignalR wire contracts (`IGameClient` callbacks and DTO/enum definitions) organized by feature subfolder while preserving the root CLR namespace `Musically.API.Contracts`.

## Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IGameClient.cs` | Strongly-typed `21`-method SignalR client callback contract for `GameHub` | Active |
| `Room/` | `RoomStatus`, `ActiveHostRoomDto`, `CreateRoomResultDto`, `HostActiveSongDto`, `SongContextDto`, `RoomPlayersPageDto`, `RoomSyncSnapshotDto` | Active |
| `Scoring/` | `ScoringMode`, `SummaryKind`, `RevealTarget`, `RevealTargetWire`, `CharRevealDto`, `PlayerSummaryDto`, `SummaryDetailsDto`, `RoomScoreboardsDto` | Active |
| `Options/` | `RoomOptionsDto`, `UpdateRoomOptionsInputDto` | Active |
| `Stage/` | `DisplayTokenResultDto` | Active |
| `Queue/` | `QueuedSongSlotDto`, `RoundQueueGroupDto`, `RoomQueueDto`, `PlaylistTrackOptionDto`, `RoundConfigInputDto`, `RoomRoundPlanDto` | Active |
| `Moderation/` | `ModerationPlayerDto`, `ModerationRosterPageDto` | Active |
| `Replay/` | `GameTapeEventKind`, `GameTapeEventDto`, `GameTapeRoundDto`, `GameTapeReplayDto` (`Musically.API.Contracts.Replay`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover all files under `Musically.API/Contracts/`. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
