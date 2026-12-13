# Shelf Index: `Musically.API/Persistence`

## Directory Mission
Role-segregated persistence abstractions, records, PostgreSQL (Dapper/`NpgsqlDataSource`) implementations, and unified `InMemoryRoomDatabase` fallbacks for rooms, players, rounds, playback state, moderation, and crash recovery.

## Subdirectory Registry

| Directory | Purpose | Status |
|---|---|---|
| [`Shared/`](Shared/) | Input validation/pagination (`RoomInputGuards`), Postgres transaction/enum helpers (`PostgresPersistenceHelpers`), and unified `InMemoryRoomDatabase` + entries | Active |
| [`Rooms/`](Rooms/) | 3 role interfaces (`IRoomCreationStore`, `IRoomMembershipStore`, `IRoomRosterReader`), DTO records, Postgres & InMemory implementations | Active |
| [`RoomState/`](RoomState/) | 6 role interfaces (`IRoundStore`, `IPlaybackStateStore`, `IRoomLifecycleStore`, `IModerationStore`, `IPlayerPresenceStore`, `IRoomRecoveryStore`), persistence records, Postgres & InMemory implementations | Active |
| [`Music/`](Music/) | `ITrackCatalogService` and `IMusicConnectionStore` contracts, validation helpers, Postgres & InMemory implementations | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these cover all persistence modules under `Musically.API/Persistence/`. For project-wide documentation, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
