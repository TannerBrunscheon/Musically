---
phase: architect
step: 3_slices
status: complete
timestamp: 2026-12-08T21:46:00-06:00
source: .plans/02_prd.md
issue: 70
total_slices: 7
approved_by_human: true
---

> **Delivery Rule (per Brain):** Every slice ships on its own branch off latest `origin/develop`, verified green and opened as its own PR targeting `develop` (`Refs #70`) before the next slice begins.

## Slice 1: Characterization Net & Wire-Contract Snapshots
- **Type**: AFK
- **Blocked by**: None
- **User stories**: US2, US3, US8
- **Acceptance criteria**:
  - [ ] Hub-level black-box characterization tests exist in `Musically.Tests/Characterization/` driving the real `GameHub` via `WebApplicationFactory<Program>` and SignalR client connections, asserting only on client-observable events, payloads, and HTTP responses across: lobby-to-finish gameplay (round start, dual-target guess/solve, song summary, auto-advance, round summary, game finish), upcoming queue edits, moderation (score adjustment and player kick), Stage Display join and display-token rotation, Room Options updates, host-token recovery, and crash recovery.
  - [ ] Wire-contract snapshot tests exist in `Musically.Tests/Characterization/` recording all `GameHub` public hub method names and parameter types, all `IGameClient` callback event names and parameter types, and representative JSON serialization snapshots for every wire DTO in `Musically.API/Contracts/`.
  - [ ] Exact pre-refactor test counts for `dotnet test Musically.sln` and `npm --prefix Musically.Web test -- --run` are recorded in `.plans/tdd_report.md` and `.docs/quality/` baseline notes, and all suites (`dotnet build`, `dotnet test`, `oxlint`, `vue-tsc`, `vite build`, Vitest) pass on the baseline codebase.
  - [ ] `Musically.Tests/Characterization/**` and `Musically.Tests/ApiIntegrationTests.cs` are designated as the frozen oracle for Slices 2 through 6.
  - [ ] Changes are committed on a dedicated branch off `origin/develop`, pushed, and opened as a PR targeting `develop` (`Refs #70`).

## Slice 2: Persistence Role Segregation & Store Split
- **Type**: AFK
- **Blocked by**: Slice 1
- **User stories**: US6, US8
- **Acceptance criteria**:
  - [ ] `IRoomStateStore` is replaced by six single-responsibility role interfaces (`IRoundStore`, `IPlaybackStateStore`, `IRoomLifecycleStore`, `IModerationStore`, `IPlayerPresenceStore`, `IRoomRecoveryStore`) under `Musically.API/Persistence/RoomState/`, and `IRoomDirectoryService` is relocated out of `Musically.API/Hubs/` and split into `IRoomCreationStore`, `IRoomMembershipStore`, and `IRoomRosterReader` under `Musically.API/Persistence/Rooms/`.
  - [ ] Each persistence role has a `Postgres*` implementation sharing `NpgsqlDataSource` (with internal SQL/mapping helpers) and an `InMemory*` implementation backed by one shared `InMemoryRoomDatabase` singleton, with one top-level type per file and folder-matching namespaces.
  - [ ] All overload cascades (`StartRoundAsync`, `StartRoundForAutoAdvanceAsync`, `CompleteRoundAsync`) are collapsed to a single signature per operation, no-op default-interface shims are removed, and duplicated display-token hash and room-options update operations have one owning role with identical executed SQL per call site.
  - [ ] Test decorators (`StrictHotPathStateStore`, `CancelAfterStartStore`, `InterceptingRoomStateStore`) are narrowed to the roles they intercept while preserving full hot-path guard coverage across all store roles touched by hub and tick paths; `RoundPersistenceTests.cs` and `PostgresPersistenceTests.cs` are split into focused files under budget.
  - [ ] `RoomEngineService` is re-wired to the role interfaces, no persistence source or test file exceeds the ~500-line soft budget without a documented justification, and the frozen oracle plus all build/lint/unit suites pass with non-decreasing test counts.
  - [ ] Changes are committed on a fresh branch off latest `origin/develop`, pushed, and opened as a PR targeting `develop` (`Refs #70`).

## Slice 3: Engine Kernel & Edge Feature Collaborators
- **Type**: AFK
- **Blocked by**: Slice 2
- **User stories**: US1, US4, US5, US8
- **Acceptance criteria**:
  - [x] Shared engine kernel types (`RoomRegistry` owning rooms and connection bindings, `HostAuthorization`, `RoomBroadcaster`, and `RoomRuntimeState.AcquireLockAsync` returning an async-disposable `RoomLockHandle` over `SyncLock`) are introduced under `Musically.API/Game/Engine/`.
  - [x] Collaborators for Lifecycle/Join, Stage Display, Room Options, Moderation, and Queue are extracted under `Musically.API/Game/{Lifecycle,Stage,Options,Moderation,Queue}/` following the decide-then-dispatch pattern (pure transition under lock returning an outcome `union`, followed by explicit post-release broadcast and persistence dispatch).
  - [x] All lock sites in the extracted collaborators use `AcquireLockAsync`, with every early release before broadcast using an explicit release call accompanied by a comment documenting the hot-path invariant.
  - [x] `GameHub` and `ProfileController` methods for the extracted features inject and call those collaborators directly, and the extracted methods are deleted from `RoomEngineService`.
  - [x] Matching tests from `RoomEngineTests.cs` are ported 1:1 (preserving test names and assertions) into per-feature test files backed by shared helpers in `Musically.Tests/Infrastructure/`, additive unit tests cover pure decide transitions without a hub or database, and a partial mapping table is recorded in `tdd_report.md`.
  - [x] No newly created or modified source/test file exceeds the ~500-line soft budget without justification, the frozen oracle plus all suites pass with non-decreasing test counts, and the slice is opened as a PR targeting `develop` (`Refs #70`).

## Slice 4: Hot-Path Collaborators, Engine Deletion & Thin `GameHub`
- **Type**: AFK
- **Blocked by**: Slice 3
- **User stories**: US1, US4, US5, US8
- **Acceptance criteria**:
  - [x] Remaining collaborators (`GameFlowService`, `PlaybackCoordinator`, `GuessEvaluationService`, `RoomTickProcessor`, `SummaryAutoAdvanceService`, `RoomRecoveryService`) are extracted under `Musically.API/Game/{Flow,Playback,Guessing,Hosting,Recovery}/` in a strictly acyclic DI dependency graph (`GameFlowService` below Playback, Guessing, Tick, and AutoAdvance) following decide-then-dispatch and `AcquireLockAsync` with explicit pre-broadcast lock releases; `RoomStatus` mutations and phase predicates are centralized into explicit FSM guard/transition methods on `RoomRuntimeState`.
  - [x] `RoomEngineService.cs` is deleted completely; `RoomTickHostedService` and all remaining `GameHub` methods inject and delegate directly to the collaborators.
  - [x] `GameHub` is split into `partial` files per feature area (`GameHub.cs` core + feature partials) backed by a `GameHubExceptionFilter` (`IHubFilter`) translating domain `ArgumentException`/`InvalidOperationException` into `HubException`, so hub methods only resolve caller identity and delegate, with zero business logic and zero SignalR method/event renames.
  - [x] All remaining tests in `RoomEngineTests.cs` are ported 1:1 into per-feature test files (eliminating the monolithic `RoomEngineTests.cs`), the complete old-to-new test mapping table is recorded in `tdd_report.md`, and additive unit tests cover pure hot-path and recovery decide transitions.
  - [x] No newly extracted `Musically.API/Game` or `Musically.API/Hubs` source file exceeds the ~500-line soft budget (`RoomRuntimeState.cs` `1,013` lines documented for Slice 5 extraction via Option A), the frozen oracle plus wire-contract snapshots and all build/lint/unit suites pass with non-decreasing test counts, and the slice is opened as a PR targeting `develop` (`Refs #70`).

## Slice 5: Contracts, Music, Auth, Core Rules/State & DI Extensions
- **Type**: AFK
- **Blocked by**: Slice 4
- **User stories**: US1, US8
- **Acceptance criteria**:
  - [x] `GameContracts.cs` is split by feature under `Musically.API/Contracts/{Room,Queue,Moderation,Stage,Options,Scoring}/` plus `IGameClient.cs` with zero wire DTO or member renames, proven by the unchanged wire-contract snapshot tests.
  - [x] `SpotifyMusicProvider` is decomposed into focused OAuth/connect, token encryption/refresh, HTTP paging client, and mapping types under `Musically.API/Music/`; `TrackCatalogService` and `MusicConnectionStore` move into `Musically.API/Persistence/Music/` with `LocalDemoTrackSeeder` separated; `MusicProviderContracts.cs` outcome unions and their case records are split into union-named files.
  - [x] `UserSyncService.cs` is reviewed and split if over the ~500-line soft budget; pure game rules move to `Musically.API/Game/Rules/`, runtime state types (`RoomRoundConfig`, `RoomRoundPlanState`, `RoomQueuePlanner`, `RoomPlayerState`, `RoundSolveRecord`, `RoomRuntimeState` — one top-level type per file) move to `Musically.API/Game/State/` AND `RoomRuntimeState`'s ~332-line `Build*`/snapshot projection builders are extracted into a dedicated projection helper so `RoomRuntimeState` itself drops below ~500 lines (`~485` lines), and hosted services live under `Musically.API/Game/Hosting/`.
  - [x] DI service registrations are grouped into `Musically.API/DependencyInjection/` extension methods (`AddMusicallyGameEngine`, `AddMusicallyPersistence`, `AddMusicallyMusicProviders`), slimming `Program.cs` while preserving the Postgres-vs-in-memory switch and single shared `NpgsqlDataSource` / PostgreSignalR backplane wiring.
  - [x] `MusicProvidersAndControllersTests.cs` is split into focused test classes, no `Musically.API` or `Musically.Tests` file (other than frozen `ApiIntegrationTests.cs`) exceeds the ~500-line soft budget without documented justification, all suites pass with non-decreasing counts, and the slice is opened as a PR targeting `develop` (`Refs #70`).

## Slice 6: Frontend Decomposition & Spec Split
- **Type**: HITL
- **Blocked by**: Slice 5
- **User stories**: US7, US8
- **Acceptance criteria**:
  - [x] `HostAudioPlayer.ts` is split into provider-agnostic `audio/audioDevices.ts`, `audio/createHostAudioPlayer.ts`, `audio/types.ts`, plus isolated `audio/local/Html5AudioPlayer.ts` and `audio/spotify/SpotifyWebPlaybackPlayer.ts` with a barrel re-export preserving existing public imports.
  - [x] `gameHubClient.ts` is decomposed internally by RPC area (host, player, stage, queue, moderation, options) behind the existing `GameHubClient` transport facade and event map.
  - [x] `HostView.vue` provides a typed `provideHostSession()` context (`InjectionKey`) sharing only the single `GameHubClient` instance, room identity/credentials, and a `readonly` reactive room projection (backed by a shared `useRoomLiveState` composable deduplicating `FullStateSync` + granular SignalR delta folding across Host, Player, and Stage); panel-specific state and actions live in panel-owned composables (`useHostTransport`, `useHostRoomOptions`, `useHostSummary`, `useStageLink`, alongside `useHostQueue` and `useHostModeration`); `useHostGame.ts` acts solely as a cross-capability coordinator (create/rejoin/recover, play-again reset, role-specific listener fan-out with owner cleanup), and `HostView.vue` composes panels without forwarding internal controller bindings while producing identical rendered DOM.
  - [x] `usePlayerGame.ts`, `useStageDisplay.ts`, `HostQueueEditorPanel.vue`, and `HostSettingsPanel.vue` are reviewed against `vue-best-practices` boundary criteria (including `readonly`/`shallowRef` discipline) and decomposed where substantial separable workflows exist.
  - [x] `views.spec.ts` and `core.spec.ts` are split into per-component and per-module spec files sharing `__tests__/helpers/`, with non-decreasing Vitest test counts.
  - [x] `npm --prefix Musically.Web run lint:oxlint` (0 warnings, 0 errors), `npm --prefix Musically.Web run build` (`vue-tsc` + `vite build`), Vitest, frozen backend oracle, and human Visual Floor sign-off (`lfe-visual-check`) all pass, and the slice is opened as a PR targeting `develop` (`Refs #70`).

## Slice 7: Integration Test Split, Engineering Standards & LoadTest Gate
- **Type**: AFK
- **Blocked by**: Slice 6
- **User stories**: US8, US9
- **Acceptance criteria**:
  - [ ] `ApiIntegrationTests.cs` is unfrozen and split mechanically by endpoint/feature area into focused test files with identical test method names, assertions, and total count.
  - [ ] `.docs/architecture/engineering-standards.md` is updated to contain dedicated sections for File/Class/Method Size Budgets, Folder and Namespace Conventions (including the C# 15 union-file rule and `partial` restriction), the Decide-Then-Dispatch Standard, and Vue Component/Composable Boundary Rules, cross-referencing ADR 8, `Musically.API/AGENTS.md`, and `Musically.Web/AGENTS.md` with accurate relative links.
  - [ ] A whole-repo size audit across `Musically.API`, `Musically.Tests`, and `Musically.Web/src` confirms no backend C# source or test file exceeds ~500 lines (class ~400, method ~50) without a documented justification in `engineering-standards.md`, and every Vue composable/component passes boundary review.
  - [ ] `Musically.LoadTest` (`20x50` concurrent swarm, crash recovery, and SLA gate) executes against local Docker Compose and passes with zero regression compared to the pre-refactor baseline (`0.9 ms` guess p95, `0.00%` error rate, full DB parity).
  - [ ] Final full-suite verification (`dotnet build`, `dotnet test`, `oxlint`, `vue-tsc`, `vite build`, Vitest) passes, and the slice is opened as a PR targeting `develop` (`Refs #70`).
