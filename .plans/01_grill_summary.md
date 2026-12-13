---
phase: architect
step: 1_grill
status: complete
timestamp: 2026-12-08T21:40:00-06:00
source: n/a
mission: "#70 — [Card 028] Refactor Oversized Files to .NET & Vue Best Practices (Zero Behavior Change)"
branch: feat/028-oversized-file-refactor
---

## Resolved Decisions

### Q1 — Engine API: no facade (Brain chose B over recommended A: "do it right")
- `RoomEngineService` is **deleted** by end of Slice 2b. `GameHub`, `RoomTickHostedService`, `ProfileController`, and tests inject focused collaborators directly.
- Extraction is incremental across Slices 2a/2b: callers migrate per feature; the shrinking residual class is never a pass-through facade.

### Q2 — Zero-behavior-change proof: characterization-first
- **Slice 0** adds hub-level black-box characterization tests over the real `GameHub` (WebApplicationFactory + SignalR client) for: lobby → round → guess/solve → song summary/auto-advance → round summary → finish; queue edits; moderation (adjust/kick); Stage Display + display-token rotation; room options; host-token recovery; crash recovery. Committed green against today's code.
- Slice 0 also adds a **wire-contract snapshot test** (SignalR hub method names/parameter shapes + `IGameClient` event names via reflection, JSON serialization snapshots of every DTO) so namespace/contract file moves are proven byte-identical.
- Slice 0 files + `ApiIntegrationTests.cs` are **frozen** for the mission (oracle).
- Engine unit tests are ported **1:1** (same test names, same assertions, retargeted to collaborators). A mapping table (old test → new class/test) is recorded in `tdd_report.md`. Test counts never decrease (baseline: `dotnet test` 206+, Vitest 53+; re-baseline exactly at Slice 0 start).

### Q3 — Shared engine kernel & lock
- Kernel: `RoomRegistry` (rooms + connection bindings, `TryGetRoom` / `RequireRoom`), `HostAuthorization`, `RoomBroadcaster` (group targeting + chunked reveal broadcasts).
- Strictly acyclic collaborator DAG; flow collaborators (`GameFlowService`: start round/song, round→summary transitions, finish) sit below `PlaybackCoordinator`, `GuessEvaluationService`, `RoomTickProcessor`, `SummaryAutoAdvanceService`. DI constructor cycles fail at startup.
- Lock: scoped `await using var held = await state.AcquireLockAsync(ct);` over the existing `RoomRuntimeState.SyncLock` (`SemaphoreSlim(1, 1)`), replacing all 104 manual `WaitAsync`/`Release` sites. Early-release sites use explicit `held.Release()` before broadcast, commented as a hot-path invariant.

### Q4 — File & namespace rules (refined after loading `dotnet-backend`)
- One top-level type per file; file name = type name; namespace = folder path.
- Exceptions: (1) a C# 15 native `union` and its case records share one file named after the union (e.g. `ResolvePlaylistOutcome.cs`); (2) private nested types.
- Layout: `Game/{Rules,State,Engine,Lifecycle,Flow,Playback,Guessing,Queue,Moderation,Stage,Options,Recovery,Hosting}`, `Persistence/{Rooms,RoomState,Music}`, `Contracts/{Room,Queue,Moderation,Stage,Options,Scoring}` (+ `IGameClient`), `Music/`, `DependencyInjection/` (`AddMusicallyGameEngine`, `AddMusicallyPersistence`, `AddMusicallyMusicProviders`).
- `GameHub` may be `partial` per feature area (single SignalR hub type required); hub methods only resolve identity, validate, delegate.
- C# soft budgets are hard review gates: file ≲ 500, class ≲ 400, method ≲ ~50 lines; exceedance needs a documented reason.
- Out of scope (would add deps/behavior): AutoMapper, MediatR, FluentValidation, Serilog, EF Core.

### Q5 — Host frontend: panel-owned composables (vue-best-practices)
- `HostView` calls `provideHostSession()` (typed `InjectionKey`) sharing only the single `GameHubClient` instance, room identity/credentials, and a readonly snapshot.
- Panels own focused composables (`useHostTransport`, `useHostRoomOptions`, `useHostSummary`, `useStageLink`, existing `useHostQueue` / `useHostModeration`).
- `useHostGame` shrinks to a coordinator for cross-capability sequencing only (create/rejoin/recover, play-again reset, hub listener fan-out). `HostView` template drops ~118 forwarded bindings; rendered DOM unchanged.
- Same responsibility review for `usePlayerGame` (508) and `useStageDisplay` (474).
- Vue/composable file length is a **review signal**, not an extraction threshold.
- `audio/` split (`Html5AudioPlayer`, `SpotifyWebPlaybackPlayer`, `audioDevices`, `createHostAudioPlayer`, barrel); `gameHubClient` split by RPC area behind `GameHubClient`.

### Q6 — Persistence: role-segregated stores
- `IRoomStateStore` → `IRoundStore`, `IPlaybackStateStore`, `IRoomLifecycleStore` (finish, heartbeats, display token, options), `IModerationStore`, `IPlayerPresenceStore`, `IRoomRecoveryStore`.
- `IRoomDirectoryService` → `IRoomCreationStore`, `IRoomMembershipStore`, `IRoomRosterReader`.
- Per role: `Postgres*` (shared `NpgsqlDataSource` + internal SQL/mapping helpers) and `InMemory*` backed by one shared `InMemoryRoomDatabase` singleton.
- Overload cascades (`StartRoundAsync` ×4, `StartRoundForAutoAdvanceAsync` ×4, `CompleteRoundAsync` ×2) collapse to one signature; no-op default-interface shims removed.
- Duplicated `UpdateDisplayTokenHashAsync` / `UpdateRoomOptionsAsync` (on both interfaces) get exactly one owner; executed calls/SQL stay identical to current call sites.
- Test decorators (`StrictHotPathStateStore`, `CancelAfterStartStore`, `InterceptingRoomStateStore`) narrow to the roles they intercept; `StrictHotPathStateStore` keeps guarding every role touched by hub/tick paths.

### Q6.5 — Decide-then-dispatch (Brain question on round event bus)
- Rejected for #70: in-process event bus (hides wire-observable broadcast ordering) and event-sourced round log (schema change + hot-path writes).
- Adopted standard: every collaborator **decides** under lock (pure transition → outcome `union`) and **dispatches** after release (broadcast/persist in explicit code order), generalizing existing `GuessOutcome` / `RoomTickOutcome` / `SummaryTickOutcome`.
- Recorded as **ADR 8** (Proposed).

### Q7 — Scope
- In: every file in `Musically.API`, `Musically.Tests`, `Musically.Web/src` reviewed against standards, incl. `RoomRuntimeState.cs` (→ `Game/State/`, pure move), `UserSyncService.cs`, `RoundPersistenceHostedService.cs`, `RoundPersistenceTests.cs`, `PostgresPersistenceTests.cs`; `HostQueueEditorPanel.vue` / `HostSettingsPanel.vue` reviewed per Vue boundary rules.
- `ApiIntegrationTests.cs` stays byte-frozen until all other slices are green; mechanical split (identical names/counts) as final change.
- Deferred: `Musically.LoadTest` refactor (it is the end gate) → follow-up card.

### Q8 — Slices (each = own PR to `develop`, `Refs #70`; frozen oracle + all suites green before next)
| # | Slice | Size |
| :-- | :--- | :--- |
| 0 | Characterization net + wire-contract snapshot | M |
| 1 | Persistence role split | L |
| 2a | Engine kernel + Lifecycle/Join, Stage, Options, Moderation, Queue collaborators; hub re-wire; 1:1 test port | L |
| 2b | Flow, Playback, Guessing, Tick/AutoAdvance, Recovery; delete `RoomEngineService`; thin `GameHub`; finish test port | L |
| 3 | Contracts split, Music/Spotify/TrackCatalog, UserSync, Rules/State moves, DI extensions, provider test split | M |
| 4 | Frontend (audio, hub client, host session + composables, player/stage review, spec split) | L |
| 5 | `ApiIntegrationTests` split, `engineering-standards.md`, whole-repo budget check, LoadTest gate vs `#38` baseline | S |
- Sequential (one active plan/branch at a time).

## Affected Modules
- `Musically.API/Game/**`, `Musically.API/Hubs/**`, `Musically.API/Contracts/**`, `Musically.API/Music/**`, `Musically.API/Auth/UserSyncService.cs`, `Musically.API/Controllers/ProfileController.cs`, `Musically.API/Program.cs`, new `Musically.API/Persistence/**`, `Musically.API/DependencyInjection/**`
- `Musically.Tests/**` (+ new `Musically.Tests/Infrastructure/`, `Characterization/`)
- `Musically.Web/src/{composables,audio,services,views,components/host,__tests__}/**`
- `.docs/architecture/{engineering-standards.md,architecture-decisions.md}`; `.docs/domain/signalr-hub.md` path references if any

## Risk Zones
- **Lock early-release sites** during the `AcquireLockAsync` migration — broadcast-under-lock regressions would raise hot-path latency (LoadTest p95 guard: `0.9 ms` guess p95).
- **Crash recovery** (`ReconstructRecoveredRoomAsync` ~280 lines, `ClaimAbandonedActiveRoomsAsync`) — split across Recovery collaborator + `IRoomRecoveryStore`.
- **Duplicate store operations** — choosing one owner must not change which SQL executes.
- **Wire contracts** — namespace moves must not alter SignalR method/event names or JSON shapes (snapshot test).
- **1:1 test port fidelity** — mitigated by frozen oracle + mapping table.
- **`provideHostSession` scope** — exactly one `GameHubClient` instance per Host session; listeners must clean up with owner.
- **`TreatWarningsAsErrors`** across large file moves.
- `architecture-decisions.md` now 7,186 chars (> ~6,000 atomic-doc limit) — flag for Hygiene sweep.

## Open Items
- Per-slice branch naming: recommend `feat/028-s<N>-<slug>` off latest `develop` after the prior slice merges; current branch `feat/028-oversized-file-refactor` serves Slice 0.
- Exact test baselines (`dotnet test` / Vitest counts) re-captured at Slice 0 start.
- Follow-up cards to file: `Musically.LoadTest` refactor; event-log / owner-forwarding exploration (only if multi-replica or replay/audit needed).
- Hygiene sweep due (session count 4 → 5 at this mission's close).
- No new domain terms: `CONTEXT.md` unchanged (all new names are implementation-level).
