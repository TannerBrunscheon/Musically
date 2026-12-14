# Shelf Index: `Musically.API/DependencyInjection`

## Directory Mission
Focused `IServiceCollection` extension modules slimming `Program.cs` while keeping `NpgsqlDataSource` and Postgres-vs-InMemory wiring explicit.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `PersistenceServiceCollectionExtensions.cs` | `AddMusicallyPersistence`: builds single `NpgsqlDataSource` (`MaxPoolSize = 50`) and registers Postgres vs InMemory stores + solve sink | Active |
| `MusicProvidersServiceCollectionExtensions.cs` | `AddMusicallyMusicProviders`: configures `SpotifyOptions`, `HttpClient`, Local/Spotify providers, registry, and `LocalDemoTrackSeeder` | Active |
| `GameEngineServiceCollectionExtensions.cs` | `AddMusicallyGameEngine`: registers Layer `0..4` engine kernel, grain handlers, stateless coordinators, and `GameHubExceptionFilter` | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
