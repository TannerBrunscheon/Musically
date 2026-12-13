# Engineering Standards — Musically

## Stack & Tooling
- **Backend:** `.NET 11` (`net11.0`, C# 15), `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`. Central NuGet versions live in [`Directory.Packages.props`](../../Directory.Packages.props) — never add `Version="..."` in `.csproj` files. Prefer `[ApiController]` controllers (`Controllers/`) over Minimal APIs.
- **Frontend:** `Vue 3` (`<script setup lang="ts">`), TypeScript, Vite, Pinia, Bootstrap 5, `@microsoft/signalr`. Must pass `npm --prefix Musically.Web run lint:oxlint` (0 warnings, 0 errors), `npm --prefix Musically.Web run build` (`vue-tsc --build` + `vite build`), and `npm --prefix Musically.Web test -- --run`.
- **Database:** `PostgreSQL 17` + `Flyway 13` migrations (`Musically.Database/migrations/V<N>__<slug>.sql`, backward-compatible `IF NOT EXISTS` / safe defaults; never place `DELETE` or seed statements in `migrations/`).
- **Load Harness:** `Musically.LoadTest/` tests 20 concurrent Hosts x 100 Players + SIGKILL crash recovery.

## Core vs. Boundary Separation

| Project Layer | Core (pure, unit-tested, zero DB/HTTP I/O) | Boundary (adapters, I/O, transport, UI) |
| :--- | :--- | :--- |
| **Game Logic** | `TitleSanitizer`, `RevealSchedule`, `GuessMatcher`, `ScoreCalculator`, `RoomRuntimeState` | `GameHub`, `RoomTickHostedService`, `RoomEngineService`, `Persistence/*` stores |
| **Music Sources** | Track resolution & metadata sanitization rules | `LocalDemoMusicProvider` (`/media/*`), `SpotifyMusicProvider` |
| **Auth & HTTP** | Local `returnUrl` check, CSRF header checks, admin gate rules | Logto OIDC BFF middleware, `AuthController`, `ProfileController`, `TracksController` |
| **Frontend (`Musically.Web`)** | `maskUtils.ts`, `scoreboardReveal.ts`, `guestNames.ts` | Vue views/panels, SignalR `gameHubClient`, `useHostAudio` / `IHostAudioPlayer`, Pinia stores |

Changes to **Boundary** adapters must not leak into or require changes inside pure **Core** scoring/matching/reveal logic. See [`Musically.API/AGENTS.md`](../../Musically.API/AGENTS.md) and [`Musically.Web/AGENTS.md`](../../Musically.Web/AGENTS.md).

## Stack-Specific Global Skills (`~/.agents/skills/`)
When modifying stack layers below, read and follow the installed global skill before coding or reviewing:
- **Vue 3 (`Musically.Web/**/*.vue`, `composables/*.ts`):** `vue-best-practices` (incl. `reactivity`, `sfc`, `component-data-flow`, `composables` — no monolithic views/composables).
- **`.NET 11` (`Musically.API/**`, `Musically.Tests/**`):** `dotnet-backend`.
- **PostgreSQL (`Musically.Database/**`):** `postgres-best-practices`.
- **Debugging & UI Verification:** `systematic-debugging` (on failures) and `webapp-testing` / `playwright-skill` (visual checks).
