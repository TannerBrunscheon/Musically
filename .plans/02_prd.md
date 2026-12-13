---
phase: architect
step: 2_prd
status: complete
timestamp: 2026-12-08T21:45:00-06:00
source: .plans/01_grill_summary.md
mission: "#70 — [Card 028] Refactor Oversized Files (Zero Behavior Change)"
---

## Problem Statement
Musically's core game code has grown into a handful of "god files": the room engine (~4.3k lines, ~35 public operations spanning lifecycle, playback, guessing, scoring, queue editing, moderation, Stage Display, Room Options, auto-advance, crash recovery), a 2.9k-line state store holding an interface, two implementations and 13 records, a persistence service misplaced under `Hubs/`, a 1k-line Host composable feeding ~118 forwarded bindings into `HostView`, and multi-thousand-line test files. Every upcoming gameplay feature (`#55` Drink Raffles, `#56` Teams Mode, `#69` Guess the Theme, `#68` Room Chat) would land in these same files. For the maintainer (and the AI personas working on the repo), each change today requires loading and reasoning about far more code than the change touches, increasing review cost, merge conflicts, and the risk of breaking hot-path invariants (per-room `SemaphoreSlim(1, 1)`, no sync DB I/O, `< 1 KB` deltas).

## Solution
Restructure the backend, tests, and frontend into cohesive, single-responsibility units following .NET and Vue 3 best practices — with **zero observable behavior change** for Hosts, Players, and the Stage Display. The room engine becomes a set of focused, DI-registered collaborators over a small shared kernel, each following a decide-then-dispatch pattern; persistence is segregated into role interfaces; the Host frontend becomes panel-owned composables over a scoped Host session context. Zero behavior change is proven by a frozen, hub-level characterization net and wire-contract snapshots written *before* any refactor, by 1:1 ported unit tests, and by the end-of-pipeline `Musically.LoadTest` gate against the `#38` baseline. The new standards are documented so future features keep to them.

## User Stories
1. As the maintainer, I want each game feature (queue editing, moderation, Stage Display, Room Options, playback, guessing, recovery) in its own focused unit, so that adding `#55`/`#56`/`#69`/`#68` only touches the units it concerns.
2. As the maintainer, I want a frozen black-box test net over the real `GameHub`, so that I can trust a large refactor did not change any Host, Player, or Stage Display behavior.
3. As the maintainer, I want wire-contract snapshot tests, so that moving namespaces/files provably leaves every SignalR method, `IGameClient` event, and JSON DTO byte-identical.
4. As the maintainer, I want game-state transitions to be pure decisions returning outcome unions, so that they are unit-testable without a hub or database and side-effect order is explicit.
5. As the maintainer, I want one scoped room-lock helper, so that a forgotten `Release()` is structurally impossible and early-release-before-broadcast sites are explicit and documented.
6. As the maintainer, I want persistence split into role interfaces with one owner per operation, so that each collaborator depends only on what it uses and test decorators intercept only relevant roles.
7. As the maintainer, I want Host panels to own their composables and share only a typed Host session context, so that `HostView` composes features instead of forwarding ~118 bindings.
8. As a Host, Player, or Stage Display viewer, I want the game to behave exactly as before, so that the refactor is invisible to me.
9. As a future contributor (human or AI persona), I want documented size budgets, folder/namespace conventions, the union-file rule, decide-then-dispatch, and Vue boundary rules, so that the codebase doesn't regress into god files.

## Implementation Decisions

### Backend — Engine (`Musically.API/Game`)
- **Delete the monolithic room engine** (no facade, ADR 8). Callers — `GameHub`, the tick hosted service, the profile controller, tests — inject collaborators directly. Migration is incremental per feature across two slices.
- **Shared kernel**: `RoomRegistry` (owns the room map + connection bindings; `TryGetRoom`/`RequireRoom`), `HostAuthorization` (host credential verification), `RoomBroadcaster` (hub group targeting, chunked reveal broadcasts), and a scoped lock handle obtained via `RoomRuntimeState.AcquireLockAsync` over the existing `SyncLock`. Early release before broadcast is an explicit `Release()` call.
- **Collaborators** (namespace = folder): Lifecycle/Join (create, host/player/display join, host-token recovery, claim linking, disconnect), Stage (display token get/rotate, display roster), Options (Room Options, auto-advance toggle), Moderation (roster, score adjust, kick), Queue (upcoming queue read/search/reorder/replace/add/remove/song-count/shuffle/playlist), Flow (start round/song, round→summary transition, finish game, scoreboard reveal), Playback (confirm started, pause, resume, skip, time sync), Guessing (submit/evaluate/dispatch solve), Tick (room tick, summary tick/auto-advance, heartbeat), Recovery (abandoned-room claim + reconstruction).
- **Acyclic dependency DAG**: Flow sits below Playback, Guessing, Tick, and AutoAdvance; DI cycles fail fast.
- **Decide-then-dispatch** standard: each operation decides under lock (pure transition → outcome `union`), then dispatches broadcasts/persistence after release in explicit order — generalizing the existing guess/tick/summary outcome unions.
- **Thin `GameHub`**: `partial` per feature area; methods resolve caller identity, validate input, delegate. No business logic. No method/event renames.
- **State & rules relocation**: pure rules (sanitizer, matcher, scorer, reveal schedule) → `Game/Rules`; runtime state types (one per file) → `Game/State`; hosted services → `Game/Hosting`. Logic Sovereignty unchanged (pure, I/O-free).

### Backend — Persistence (`Musically.API/Persistence`)
- Room state store segregated into role interfaces: Round, PlaybackState, RoomLifecycle, Moderation, PlayerPresence, RoomRecovery. Room directory segregated into RoomCreation, RoomMembership, RoomRosterReader.
- Each role: a Postgres implementation sharing the single `NpgsqlDataSource` (+ internal SQL/mapping helpers) and an in-memory implementation backed by one shared in-memory "database" singleton.
- Overload cascades collapse to one signature per operation; no-op default-interface shims removed.
- Duplicated display-token and room-options update operations get exactly one owner; the executed SQL per call site is unchanged.
- Persistence records/request types live with their role, one per file.
- Music connection store + track catalog move to `Persistence/Music`; local demo seeder separated.

### Backend — Contracts, Music, Auth, DI
- Contracts split per feature (Room, Queue, Moderation, Stage, Options, Scoring) + `IGameClient`; **no DTO/member renames** (wire unchanged).
- Spotify provider split into OAuth/connect, token encryption/refresh, HTTP paging client, and mapping units; outcome unions in union-named files.
- User sync service reviewed against budgets.
- DI registration grouped into `AddMusicallyGameEngine()`, `AddMusicallyPersistence(...)`, `AddMusicallyMusicProviders(...)`; `Program.cs` slimmed. The Postgres-vs-in-memory switch and shared `NpgsqlDataSource` / PostgreSignalR backplane wiring are preserved exactly.

### Frontend (`Musically.Web/src`)
- `provideHostSession()` (typed `InjectionKey`) owned by `HostView`: single `GameHubClient` instance, room identity/credentials, readonly snapshot.
- Panel-owned composables: transport, room options, summary, stage link, plus existing queue/moderation. `useHostGame` → coordinator for cross-capability sequencing only (create/rejoin/recover, play-again reset, hub listener fan-out with owner cleanup).
- Player and Stage Display composables get the same responsibility review.
- Audio module split (HTML5 player, Spotify Web Playback player, device enumeration, factory) behind a barrel; hub client split by RPC area behind the existing `GameHubClient` facade/event map (the hub client facade is retained because it is the transport boundary, not a feature coordinator).
- Rendered DOM, routes, and user flows unchanged. Vue file length is a review signal, not a hard threshold.

### Architectural decisions
- **ADR 8** (Proposed): facade-free collaborators, role-segregated stores, decide-then-dispatch; event bus / event-sourced round log rejected for now.
- File rules: one top-level type per C# file, name = type, namespace = folder; exceptions — union + case records share the union-named file; private nested types.
- C# budgets (hard review gate): file ≲ 500, class ≲ 400, method ≲ ~50 lines; exceedance documented.

### Schema changes
- **None.** No Flyway migrations.

### API contracts
- **None changed.** SignalR hub methods, `IGameClient` events, HTTP endpoints, and JSON DTO shapes are byte-identical (proven by snapshot tests).

## Testing Decisions
- **Characterization net (Slice 0, frozen)**: black-box tests driving the real `GameHub` through `WebApplicationFactory<Program>` + SignalR client connections, asserting only on client-observable events/payloads and HTTP responses — never on internals. Flows: lobby → round → guess/solve → song summary/auto-advance → round summary → finish; queue edits; moderation; Stage Display + display-token rotation; Room Options; host-token recovery; crash recovery. Must pass on current code before any refactor commit.
- **Wire-contract snapshots (Slice 0, frozen)**: reflection over hub methods (names, parameter types) and `IGameClient` events; JSON serialization snapshots of every DTO with representative values.
- **Frozen oracle**: Slice 0 tests + `ApiIntegrationTests` unchanged until Slice 5 (mechanical split only).
- **1:1 port**: engine tests retargeted to collaborators with identical names and assertions; mapping table in `tdd_report.md`; counts never decrease.
- **New pure tests**: decide-phase transitions get direct unit tests (no hub/DB), additive only.
- **Hot-path guard**: `StrictHotPathStateStore`-style decorator preserved across all store roles touched by hub/tick paths.
- **Frontend**: existing SSR/unit specs split per component/module with shared helpers; composable tests target public consumer-facing state/actions.
- **Gates per slice**: `dotnet build` (warnings as errors), `dotnet test`, `oxlint`, `npm run build` (`vue-tsc` + `vite build`), Vitest. **End gate**: `Musically.LoadTest` 20×50 + crash recovery + SLA vs `#38` baseline (`0.9 ms` guess p95, `0.00%` errors, DB parity).
- **Prior art**: `RoomEngineTests` (fake hub context, recording clients, manual time provider, strict hot-path store), `ApiIntegrationTests` (WebApplicationFactory), `RoomEngineDatabaseFixture`, `__tests__/views.spec.ts` (SSR mounting).

## Out of Scope
- Any behavior, UI, routing, SignalR/HTTP contract, or DB schema change.
- New dependencies (AutoMapper, MediatR, FluentValidation, Serilog, EF Core).
- In-process event bus or event-sourced round log (future card only if multi-replica owner-forwarding or replay/audit is needed).
- Refactoring `Musically.LoadTest` (follow-up card; it is the end gate).
- Performance optimization beyond preserving the current baseline; Vue `ref`→`shallowRef` sweeps unrelated to decomposition.
- Changing `numReplicas = 1` / PostgreSignalR topology.
