# Shelf Index: `Musically.Tests/Infrastructure`

## Directory Mission
Shared xUnit database fixtures, sequential collection definitions, store bundles, and single-role test decorators used across backend integration and unit test suites.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `RoomEngineDatabaseFixture.cs` | Isolated `test_room_engine` schema fixture + `RoomEngineCollection` for Postgres engine/collaborator tests | Active |
| `EngineTestDoubles.cs` | Shared `ManualTimeProvider`, `FakeHubContext`, `RecordingGroupManager`, and `TestCookieAuthHandler` doubles | Active |
| `EngineTestHarness.cs` | Boots an isolated localhost Orleans silo, `TestRoomStateObserver`, `ActiveRoomRegistry`, `RoomBroadcaster`, and Layer `1..4` services (`CreateStrictHarness`) | Active |
| `EngineTestUtilities.cs` | Shared async polling (`WaitUntilAsync`), SignalR WebSocket connection helper, and UTF-8 JSON size check | Active |
| `TestMigrationRunner.cs` | Locates `Musically.sln`, applies Flyway SQL migrations, truncates tables | Active |
| `PostgresDatabaseFixture.cs` | Shared PostgreSQL 17 (`public` schema) fixture + OIDC principal helper | Active |
| `PostgresPersistenceCollection.cs` | xUnit collection preventing parallel truncation races on `public` schema | Active |
| `MusicProvidersDatabaseFixture.cs` | Isolated `test_music_providers` schema fixture + `MusicProvidersCollection` for provider/controller Postgres tests | Active |
| `MusicProviderTestDoubles.cs` | Shared `MusicProviderTestFactory`, `FakeSpotifyHttpHandler`, `DelegateHttpMessageHandler`, and `MockR2MusicProvider` | Active |
| `RoundPersistenceDatabaseFixture.cs` | Isolated `test_round_persistence` schema fixture + track/room seed helpers | Active |
| `RoundPersistenceCollection.cs` | xUnit collection preventing parallel schema/table races in round tests | Active |
| `InMemoryStoreBundle.cs` | Wires all 11 InMemory role stores plus synchronous `InMemoryRoomEventSink` + `RoomEventRelationalProjector` to one `InMemoryRoomDatabase` | Active |
| `PostgresStoreBundle.cs` | Wires all 11 Postgres role stores plus `PostgresRoomEventProjectorBackend` + `RoomEventPersistenceHostedService` to one `NpgsqlDataSource` | Active |
| `HotPathCallGuard.cs` | Call counter and fail-on-hot-path assertion guard | Active |
| `StrictHotPathStoreSet.cs` | Guards all 7 `RoomState` role stores to assert zero synchronous DB I/O on ticks/guesses while buffering `IRoomEventSink` | Active |
| `CancelAfterStartRoundStore.cs` | Single-role `IRoundStore` decorator simulating client cancellation after commit | Active |
| `InterceptingRoundStore.cs` | Single-role `IRoundStore` decorator for slow/failing `CompleteRoundAsync` tests | Active |
| `InterceptingRecoveryStore.cs` | Single-role `IRoomRecoveryStore` decorator for recovery/tick isolation tests | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For project-wide documentation, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
