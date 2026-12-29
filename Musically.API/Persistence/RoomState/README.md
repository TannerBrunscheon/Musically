# Shelf Index: `Musically.API/Persistence/RoomState`

## Directory Mission
Authoritative room-state persistence role interfaces (`IRoundStore`, `IRoomLifecycleStore`, `IModerationStore`, `IPlayerPresenceStore`, `IRoomRecoveryStore`, `IRoomEventStore`), shared request/record models in `Models/`, and PostgreSQL implementations in `Postgres/`. (`IPlaybackStateStore` was retired in `#166` / ADR 12.)

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IRoundStore.cs` / `IRoomLifecycleStore.cs` / `IModerationStore.cs` / `IPlayerPresenceStore.cs` / `IRoomRecoveryStore.cs` / `IRoomEventStore.cs` | 6 single-responsibility room state persistence role interfaces | Active |
| [`Models/`](Models/) | `CompleteRoundPersistenceOptions.cs`, `KickPlayerPersistenceRequest.cs`, `RoomEventPersistenceRecords.cs`, `RoomOptionsPersistenceRequest.cs`, `ScoreAdjustmentPersistenceRequest.cs` | Active |
| `Postgres/` | 7 Postgres role stores + `PostgresRecoveryQueryHelpers` & `PostgresRoundStartHelper` (`Musically.API.Persistence.RoomState.Postgres`) | Active |
| `Postgres/` | 6 PostgreSQL role stores (`Musically.API.Persistence.RoomState.Postgres`) | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
