# Engineering Standards — Musically

## Index
- Stack & Tooling
- Core vs. Boundary Separation
- File, Class & Method Size Budgets
- Folder & Namespace Conventions
- Orleans Serialization & Event Schema Versioning
- Decide-Then-Dispatch Standard
- Vue Component & Composable Boundary Rules
- Stack-Specific Global Skills

## Stack & Tooling
- **Backend:** `.NET 11` (`net11.0`, C# 15), `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`. Central NuGet versions live in [`Directory.Packages.props`](../../Directory.Packages.props) — never add `Version="..."` in `.csproj` files. Prefer `[ApiController]` controllers (`Controllers/`) over Minimal APIs.
- **Frontend:** `Vue 3` (`<script setup lang="ts">`), TypeScript, Vite, Pinia, Bootstrap 5, `@microsoft/signalr`. Must pass `npm --prefix Musically.Web run lint:oxlint` (0 warnings, 0 errors), `npm --prefix Musically.Web run build` (`vue-tsc --build` + `vite build`), and `npm --prefix Musically.Web test -- --run`.
- **Database:** `PostgreSQL 19` + `Flyway 13` migrations (`Musically.Database/migrations/V<N>__<slug>.sql`, backward-compatible `IF NOT EXISTS` / safe defaults; never place `DELETE` or seed statements in `migrations/`).
- **Load Harness:** `Musically.LoadTest/` tests 20 concurrent Hosts x 100 Players + SIGKILL crash recovery.

## Core vs. Boundary Separation

| Project Layer | Core (pure, unit-tested, zero DB/HTTP I/O) | Boundary (adapters, I/O, transport, UI) |
| :--- | :--- | :--- |
| **Game Logic** | `TitleSanitizer`, dual-target `RevealScheduleBuilder` (`BuildCombined` only), `GuessMatcher`, `ScoreCalculator`, `RoomRuntimeState`, `Decide*` transitions | `GameHub`, `RoomGrain` + `Grains/*Handler`, `Stage`/`Options`/`Moderation`/`Queue`/`Replay`, `Gateways/RoomRecoveryService`, `Persistence/*` stores |
| **Music Sources** | Track resolution & metadata sanitization rules | `LocalDemoMusicProvider` (`/media/*`), `SpotifyMusicProvider` |
| **Auth & HTTP** | Local `returnUrl` check, CSRF header checks, admin gate rules | Logto OIDC BFF middleware, `AuthController`, `ProfileController`, `TracksController` |
| **Frontend (`Musically.Web`)** | `maskUtils.ts`, `scoreboardReveal.ts`, `guestNames.ts` | Vue views/panels, SignalR `gameHubClient`, `useHostAudio` / `IHostAudioPlayer`, Pinia stores |

Changes to **Boundary** adapters must not leak into or require changes inside pure **Core** scoring/matching/reveal logic. See [`Musically.API/AGENTS.md`](../../Musically.API/AGENTS.md) and [`Musically.Web/AGENTS.md`](../../Musically.Web/AGENTS.md).

## File, Class & Method Size Budgets

All production and test files across `Musically.API`, `Musically.Tests`, and `Musically.Web/src` must stay within soft maintainability ceilings unless explicitly justified here:

| Artifact | Target Ceiling | Hard Review Trigger | Policy & Current Repo Status |
| :--- | :--- | :--- | :--- |
| Source / Test File | `<= ~400` lines | `> 500` lines | Split by capability/domain; zero `.cs`, `.ts`, `.vue`, or `.css` files in `Musically.API`, `Musically.Tests`, or `Musically.Web/src` currently exceed `500` lines (`RoomGrain.cs` `492`L, `HostAdminMonitorPanel.vue` `477`L, `RoundQueueServiceTests.cs` `420`L). |
| Type / Class / Record | `<= ~300` lines | `> 400` lines | Cohesive single responsibility per type; extract projection/mutation helpers (`RoomLeaderboardProjections`, `RoomSyncProjections`, `QueuePlanMutationHelper`) when a domain entity grows. |
| Method / Function / Action | `<= ~35` lines | `> 50` lines | Decompose hot-path collaborators into private decision/transition steps and extract large `.vue` handlers into domain composables. |
| Component Template + Script | `<= ~350` lines | `> 480` lines | Extract sub-cards, modals, and co-located `<style scoped>` blocks (or feature sheets like `styles/reveal-board.css`) before a panel accumulates multiple workflows. |

Any exception (`> 500` lines) requires a documented entry in this section explaining why splitting would harm cohesion rather than improve it.

## Folder & Namespace Conventions
- **Isolate Enumerated Implementations & Pluggable Backends:** Whenever an abstraction or domain has multiple enumerated implementations or storage backends, keep provider-agnostic interfaces, outcome unions, and shared contracts at the parent folder level and isolate each concrete implementation inside its own dedicated subfolder and matching CLR namespace (or TypeScript directory) so it is immediately clear where to add new implementations in the future:
  - Music providers (`IMusicProvider`): `Musically.API/Music/Local/` and `Musically.API/Music/Spotify/` (root `Music/` stays provider-agnostic).
  - Persistence domains & storage backend: `Musically.API/Persistence/{Rooms,RoomState,Music/Connections,Music/Catalog,Projectors,Leagues}/` keep role interfaces and contracts at the domain level with PostgreSQL implementations in `Postgres/` subfolders/namespaces (PostgreSQL is the sole persistence backend; see ADR 12).
  - Host audio drivers (`IHostAudioPlayer`): `Musically.Web/src/audio/local/` (`Html5AudioPlayer.ts`) and `Musically.Web/src/audio/spotify/` (`SpotifyWebPlaybackPlayer.ts`, `spotifyApi.ts`, `spotifyTypes.ts`) isolate provider drivers while keeping root `audio/` provider-agnostic (`types.ts`, `audioDevices.ts`, `createHostAudioPlayer.ts`, `HostAudioPlayer.ts` barrel).
- **Practical Depth Over Flat Clutter (Zero Empty Pass-Through Folders):** Folder depth is welcome whenever it clarifies boundaries or future extension points, **except** never create an empty intermediate wrapper folder that has only one subfolder underneath it and no sibling files or subfolders.
- **Namespace Alignment & Wire Stability:** Every backend subfolder defines a matching CLR namespace (`Musically.API.<Area>.<Subfolder>`), **except** `Musically.API/Contracts/{Room,Scoring,Options,Stage,Queue,Moderation}/` and `Musically.API/Game/State/` which retain `Musically.API.Contracts` and `Musically.API.Game` namespaces to preserve wire-contract stability and clean DI/test imports (see [`architecture-decisions.md#adr-8`](architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch)).
- **C# 15 Discriminated Union File Rule:** Place each C# 15 `union` (and its tightly coupled private/nested result case records, or split large domain union sets into per-capability `<Domain>Outcomes.cs` files) in dedicated `*Outcomes.cs` / `*Outcome.cs` files rather than mixing public `union` declarations into service or persistence class files.
- **`partial` Class Restriction:** Do **not** use `partial` across engine services, state objects, or persistence classes to hide file size — decompose collaborators or helpers instead. `partial` is restricted solely to source-generated types (e.g., logging/regex) and `Musically.API/Hubs/GameHub.cs` (`GameHub.*.cs` method grouping per Hub surface).

## Orleans Serialization & Event Schema Versioning

- **`[Id(N)]` Ordinal Convention:** Every `[GenerateSerializer]` record, struct, and DTO must list contiguous, zero-based, monotonic `[Id(N)]` ordinals with zero duplicates or gaps (starting at `Id(0)`). An automated CI reflection test in `Musically.Tests/Contracts/` scans the assembly and fails the build on violations — new properties append the next sequential `Id`.
- **`RoomEventEnvelope` & `RoomRuntimeSnapshot` `CurrentSchemaVersion`:** `RoomEventEnvelope` carries `CurrentSchemaVersion = 1`; `RoomRuntimeSnapshot` carries `CurrentSchemaVersion = 2` (bumped in `#123` Slice 3 for the `LastSongPoints` JSON-key rename, with `UpgradeSnapshotPayload` recursively upcasting v1 camelCase keys). Adding a new field to a persisted event or snapshot contract bumps the version and adds a corresponding `UpgradePayload` / `UpgradeSnapshotPayload` case transforming old payload JSON to the new schema before deserialization, protecting the event log from tearing.
- **Golden v1 Replay Fixtures:** Frozen JSON event/snapshot fixtures validate deterministic round-trip parity through `RoomEventSerializer`, `RoomSnapshotMapper`, and `GameTapeReplayBuilder`. See [`simulation-harness.md`](simulation-harness.md).
- **Dual-Target Wire Only:** `IGameClient` round-end flows through `StageSummaryUpdated` + `StandingsUpdated` (+ `GameEnded`), masks are dual-target (`CurrentTitleMask` / `CurrentArtistMask`), and Hub creation/options/advance standardize on `CreateGameRoom` (7-arg, default `totalRounds = 3` via `RoomDomainRules.DefaultTotalRounds`), `UpdateRoomOptions`, and `StartNextRound`.

## Decide-Then-Dispatch Standard
Backed by [ADR 8](architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch), [ADR 10](architecture-decisions.md#adr-10-single-threaded-orleans-room-grains-iroomgrain-over-75-event-log-sink), and [ADR 11](architecture-decisions.md#adr-11-4-layer-pure-n-level-kernel-03--reactive-roomevent-relational-projector):
- **Single-Threaded Grain Turn Decision, External Pre-/Post-Turn Side Effects:** Inside `RoomGrain` (`Musically.API/Game/Grains/`), turns mutate `RoomRuntimeState` sequentially without per-room mutexes via pure `Decide*` modules and `#75` `IRoomEventSink`, while slow external HTTP (Spotify) and pre-grain directory/track lookups execute in Edge `Musically.API/Gateways/` coordinators outside grain turns (and async auto-advance calls out via `GrainGatewayPorts`).
- **Strict Layer `0..3` Acyclic DAG & Infrastructure Purity (`EngineArchitectureDagTests`):** Dependencies in `Musically.API.Game.*` must flow strictly downward (`Engine/State/Events/Rules 0` -> `Shared 1` -> pure isolated Layer `2` feature/tick evaluators `Flow/Tick/Stage/Options/Moderation/Queue/Playback/Guessing/Replay` -> Orleans host `Grains 3`) following the uniform Layers `1–3` rule (`targetLayer < sourceLayer` or same namespace — zero cross-namespace sibling edges at any layer), with `[EngineLayer]` parity on every engine type, zero `Persistence.*`/`Npgsql`/`Orleans.*`/`SignalR`/`Hubs` runtime types across `Layers 0–2`, zero `Persistence.*`/`Npgsql`/`Music.*` inside `Layer 3`, zero `SemaphoreSlim` room locks, and zero `IServiceProvider` service locators. See [`engine-layers.md`](engine-layers.md) and [`Musically.API/Game/README.md`](../../Musically.API/Game/README.md) for the complete architecture, walkthroughs, and layer table.
- **Explicit FSM Transitions:** `RoomRuntimeState.Status` uses `private set` and mutates exclusively via explicit guarded transition methods backed by `RoomStateMachine.AllowedTransitions` (`7x7`), preventing invalid ad-hoc phase jumps across collaborators.
- **Layer-0 Projection Split:** `Musically.API/Game/State/` keeps projections in two cohesive Layer `0` Kernel extension classes — `RoomLeaderboardProjections` (leaderboard and scoreboard families, plus shared internal round-score helpers) and `RoomSyncProjections` (sync DTOs, persistence snapshots, queue, and host-active-song) — under `namespace Musically.API.Game`, keeping call sites as extension methods.
- **Room Group Naming & Domain Rule Ownership (`RoomDomainRules`):** Layer `0` `RoomDomainRules` is the sole owner of room group-name construction (`RoomGroupPrefix`, `HostGroup`, `DisplayGroup`, `PlayersGroup`, plus `NormalizeRoomCode` as the group-key helper) as well as domain constants, room-code validation and generation, round/song clamping, and roster capping. Hubs, Grains, Edge services, Auth, Persistence, Simulation, and tests call `RoomDomainRules` directly; there is no `Hubs/GameGroupNames.cs` alias.

## Vue Component & Composable Boundary Rules
Backed by [`Musically.Web/AGENTS.md`](../../Musically.Web/AGENTS.md) and `vue-best-practices`:
- **Scoped Session Context (`provideHostSession`):** `HostView.vue` provides a typed `InjectionKey` (`HostSessionContext`) exposing only the singleton `GameHubClient`, room identity/credentials, and a `readonly` reactive room projection — never dumping controller internals through multi-level props.
- **Capability-Owned Composables:** Panel state and actions live inside single-workflow composables (`Musically.Web/src/composables/host/*`, `usePlayerGuess`, `useSpotifySetup`, `useGameTimers`, `useScoreboards`, `useLobbyRoster`); `useHostGame.ts` acts solely as a lifecycle/listener coordinator with explicit teardown on unmount.
- **Shared Live State & Shallow Reactivity:** `useRoomLiveState.ts` owns the canonical `FullStateSync` snapshot and incremental SignalR delta folding via `shallowRef` + `computed` + `readonly` exports across Host, Player, and Stage views. Replace immutable arrays/objects atomically rather than mutating deep reactive proxies.
- **Focused Presentation Panels:** Keep view panels (`components/host/`, `components/player/`) thin, extract sub-cards/modals when templates grow, and co-locate component-only styling in `<style scoped>` blocks (with shared cross-view board tiles in `styles/reveal-board.css`).

## Stack-Specific Global Skills (`~/.agents/skills/`)
When modifying stack layers below, read and follow the installed global skill before coding or reviewing:
- **Vue 3 (`Musically.Web/**/*.vue`, `composables/*.ts`):** `vue-best-practices` (incl. `reactivity`, `sfc`, `component-data-flow`, `composables` — no monolithic views/composables).
- **`.NET 11` (`Musically.API/**`, `Musically.Tests/**`):** `dotnet-backend`.
- **PostgreSQL (`Musically.Database/**`):** `postgres-best-practices`.
- **Debugging & UI Verification:** `systematic-debugging` (on failures) and `webapp-testing` / `playwright-skill` (visual checks).
