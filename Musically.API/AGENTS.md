# Musically.API Rules

Full solution context lives in [../AGENTS.md](../AGENTS.md) and [../docs/architecture.md](../docs/architecture.md). Style enforced at build time by `.editorconfig` is not repeated here.

* **Target & Packages:** `net10.0`, `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`. All NuGet package versions live in `Directory.Packages.props` — never put `Version="..."` in a `.csproj`.
* **Hot-Path Discipline:** Zero synchronous database I/O inside SignalR Hub methods or `RoomTickHostedService` ticks. Mutate `RoomRuntimeState` under per-room `SemaphoreSlim(1, 1)`, dispatch delta payloads (`< 1 KB`), and enqueue solves to `Channel<RoundSolveEvent>`.
* **Self-Hosted Auth & Multi-Replica Cookies:** Use ASP.NET Core Cookie Authentication (`HttpOnly`, `Secure`, `SameSite=Lax`, `401` JSON on `/api/*` challenge) with `PasswordHasher<User>` and a Postgres-backed `IXmlRepository` (`data_protection_keys`) so all replicas decrypt cookies identically. Do not put `[Authorize]` on `GameHub` itself—enforce `[Authorize]` per method (`CreateRoom`) and cache `user_id` in memory on join. Never broadcast secret `playerSessionId`; broadcast public `playerId`.
* **PostgreSignalR Backplane:** Use a shared `NpgsqlDataSource` with `ChannelRouting.Shared` and `AddBackplaneTablePayloadStrategy` (`docs/architecture.md`). Keep routing uniform across all replicas.
* **Testable Business Logic:** Keep pure logic (metadata sanitization, reveal schedule generation, Damerau-Levenshtein matching, decay scoring, health builders) free of DB/HTTP/Hub I/O so it is unit-tested in `Musically.Tests`.
* **Database Migrations:** Schema changes go in `Musically.Database/migrations/V<N>__<slug>.sql` and must be backward-compatible (`IF NOT EXISTS`, safe defaults). Never put `DELETE` or seed statements in `migrations/`.
