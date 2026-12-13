# Shelf Index: `Musically.Tests/Game`

## Directory Mission
Focused unit and integration suites for extracted game engine collaborators and their pure `Decide*` domain logic.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomLifecycleServiceTests.cs` | Lifecycle/join/recovery/roster integration tests + pure `LifecycleDecisions` unit tests | Active |
| `StageDisplayServiceTests.cs` | Stage display token auth/rotation integration test + pure `StageDisplayDecisions` unit tests | Active |
| `RoomOptionsServiceTests.cs` | Live/Lobby options Postgres integration test + pure `RoomOptionsDecisions` unit tests | Active |
| `RoomModerationServiceTests.cs` | Moderation roster/score-adjustment/kick Postgres tests + pure `ModerationDecisions` unit tests | Active |
| `RoundQueueServiceTests.cs` | Pre-materialized queue Postgres/InMemory tests + pure `QueueOutcomeBuilder` unit tests | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
