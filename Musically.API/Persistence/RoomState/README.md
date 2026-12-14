# Shelf Index: `Musically.API/Persistence/RoomState`

## Directory Mission
Authoritative room-state persistence role interfaces (`IRoundStore`, `IPlaybackStateStore`, `IRoomLifecycleStore`, `IModerationStore`, `IPlayerPresenceStore`, `IRoomRecoveryStore`) and shared records at root, with backend implementations isolated into `Postgres/` and `InMemory/`.

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IRoundStore.cs` / `IPlaybackStateStore.cs` / `IRoomLifecycleStore.cs` / `IModerationStore.cs` / `IPlayerPresenceStore.cs` / `IRoomRecoveryStore.cs` / `IRoomEventStore.cs` | 7 single-responsibility room state persistence role interfaces (incl. `GetRoomStatusAsync` on `IRoomLifecycleStore`) | Active |
| `CompleteRoundPersistenceOptions.cs` / `KickPlayerPersistenceRequest.cs` / `PlayerScoreSnapshotRecord.cs` / `Recovered*.cs` / `RoomEventPersistenceRecords.cs` / `RoomOptionsPersistenceRequest.cs` / `ScoreAdjustmentPersistenceRequest.cs` / `SelectedTrack.cs` / `StartedRoundRecord.cs` | Shared persistence request/recovery/event records (`Musically.API.Persistence.RoomState`) | Active |
| `Postgres/` | 7 Postgres role stores + `PostgresRecoveryQueryHelpers` & `PostgresRoundStartHelper` (`Musically.API.Persistence.RoomState.Postgres`) | Active |
| `InMemory/` | 7 InMemory role stores (`Musically.API.Persistence.RoomState.InMemory`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
