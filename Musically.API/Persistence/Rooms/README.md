# Shelf Index: `Musically.API/Persistence/Rooms`

## Directory Mission
Room directory contracts and records (`IRoomCreationStore`, `IRoomMembershipStore`, `IRoomRosterReader`) at root, with backend implementations isolated into `Postgres/` and `InMemory/`.

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| `IRoomCreationStore.cs` / `IRoomMembershipStore.cs` / `IRoomRosterReader.cs` | Segregated room creation, membership/host-recovery, and paginated roster role interfaces | Active |
| `CreateRoomHierarchyOptions.cs` | Shared room creation hierarchy options (`Musically.API.Persistence.Rooms`); domain `PlayerJoinDirectoryResult`, `PlayerJoinResult`, & `RoomRoundPlanSpec` live in `Musically.API.Game` | Active |
| `Postgres/` | `PostgresRoomCreationStore`, `PostgresRoomMembershipStore`, `PostgresRoomRosterReader`, `PostgresRoomQueryHelpers` | Active |
| `InMemory/` | `InMemoryRoomCreationStore`, `InMemoryRoomMembershipStore`, `InMemoryRoomRosterReader`, `InMemoryRoomSnapshotHelper` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
