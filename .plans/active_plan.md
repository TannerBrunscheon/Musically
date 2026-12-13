---
phase: architect
step: 4_active_plan
status: complete
timestamp: 2026-12-13T12:20:00-06:00
source: .plans/03_slices.md
slice: "Slice 7: Integration Test Split, Engineering Standards & LoadTest Gate"
---

## Problem Statement
Slices 1–6 refactored `Musically.API`, `Musically.Tests` domain/engine suites, and `Musically.Web/src` behind frozen black-box characterization tests and `Musically.Tests/ApiIntegrationTests.cs` (`792` lines). To complete Issue `#70` (`[Card 028]`):
1. `Musically.Tests/ApiIntegrationTests.cs` (`792` lines, `10` `[Fact]` tests) must be unfrozen and split by endpoint/feature area with identical test names, assertions, and total count.
2. `.docs/architecture/engineering-standards.md` needs permanent, concise sections capturing the enforced engineering standards established across Slices 1–6 (size budgets, folder/namespace conventions + C# 15 union/`partial` rules, Decide-Then-Dispatch, Vue boundaries) cross-linked to ADR 8, `Musically.API/AGENTS.md`, and `Musically.Web/AGENTS.md`.
3. A whole-repo size audit across `Musically.API`, `Musically.Tests`, and `Musically.Web/src` must confirm compliance, and `Musically.LoadTest` (`20x50` swarm + API crash recovery + SLA gate) must execute against local Docker Compose with zero regression from baseline (`0.9 ms` guess p95, `0.00%` error rate, `4000/4000` DB parity).

## Proposed Solution
1. **Unfreeze & Split `Musically.Tests/ApiIntegrationTests.cs` into `Musically.Tests/Integration/`:**
   - Delete `Musically.Tests/ApiIntegrationTests.cs` after moving every helper and all `10` `[Fact]` tests verbatim (preserving exact method names and assertions, in `namespace Musically.Tests.Integration;`) into:
     - `Musically.Tests/Integration/ApiIntegrationTestBase.cs` (`TestUserContext`, `TestCookieAuthHandler`, `CreateFactory`, `CreateCsrfJsonRequest`, `CreateHubConnection`)
     - `Musically.Tests/Integration/AuthIntegrationTests.cs` (`5` auth/health/CORS/OIDC `[Fact]` tests)
     - `Musically.Tests/Integration/GameHubAndWebSocketIntegrationTests.cs` (`2` WebSocket origin + GameHub authz/guest `[Fact]` tests)
     - `Musically.Tests/Integration/ProfileAndTelemetryIntegrationTests.cs` (`3` profile/guest-claim/rate-limit/OTel `[Fact]` tests + `StubUserSyncService` + `InMemoryActivityExporter`)
   - Note: `Characterization/**` (`WireContractSnapshotTests.cs` 301L, `GameplayCharacterizationTests.cs` 305L, `HostAdminAndStageCharacterizationTests.cs` 417L) already satisfy size budgets and stay intact.
2. **Update `.docs/architecture/engineering-standards.md`, `.docs/architecture/architecture-decisions.md` (ADR 8 status → Accepted), `.docs/architecture/README.md`, and `.docs/quality/validation-baselines.md`:**
   - Add dedicated sections to `engineering-standards.md`:
     - **File, Class & Method Size Budgets** (~500 file, ~400 class, ~50 method; policy for documented exceptions; note verified current ceilings across `Musically.API` 495L, `Musically.Tests` <= 420L post-split, `Musically.Web/src` 477L).
     - **Folder & Namespace Conventions** (keep Extensibility & Zero Empty Pass-Through rules, add C# 15 union-file rule and `partial` class restriction).
     - **Decide-Then-Dispatch Standard** (pure lock-held decision returning outcome `union`, post-release broadcast/persistence dispatch, Layer `0..4` DAG + explicit `RoomStateMachine` FSM).
     - **Vue Component & Composable Boundary Rules** (`provideHostSession()` `InjectionKey` scoped session context, panel-owned composables, `useRoomLiveState` `shallowRef` + `computed` + `readonly` projection).
   - Cross-link ADR 8 (`./architecture-decisions.md#adr-8-facade-free-engine-collaborators-role-segregated-stores--decide-then-dispatch`), `../../Musically.API/AGENTS.md`, `../../Musically.Web/AGENTS.md`, and `../../Musically.API/Game/README.md`.
   - Update `engineering-standards.md` description in `.docs/architecture/README.md`.
3. **Whole-Repo Size & Boundary Audit + LoadTest Gate + Full Verification:**
   - Audit every non-bin/obj file in `Musically.API/`, `Musically.Tests/`, and `Musically.Web/src/` line counts and verify zero violations.
   - Run `./scripts/run-loadtest.sh compose standard` (`20x50` = `1,020` WS, full game + `musically_api_local` SIGKILL crash recovery + SLA gate) against Docker Compose, and append measured baseline row to `.docs/quality/validation-baselines.md`.
   - Run `dotnet build Musically.sln --no-restore`, `dotnet test Musically.sln --no-build` against local Postgres 17 (`292/292` expected), `npm --prefix Musically.Web run lint:oxlint`, `npm --prefix Musically.Web run build`, and `npm --prefix Musically.Web test -- --run`.

## Affected Documents
- `.docs/architecture/engineering-standards.md`
- `.docs/architecture/architecture-decisions.md` (mark ADR 8 `Accepted`)
- `.docs/architecture/README.md`
- `.docs/quality/validation-baselines.md`

## Affected Code Files
- Delete: `Musically.Tests/ApiIntegrationTests.cs`
- Create: `Musically.Tests/Integration/ApiIntegrationTestBase.cs`
- Create: `Musically.Tests/Integration/AuthIntegrationTests.cs`
- Create: `Musically.Tests/Integration/GameHubAndWebSocketIntegrationTests.cs`
- Create: `Musically.Tests/Integration/ProfileAndTelemetryIntegrationTests.cs`

## Step-by-Step Implementation
1. Split `Musically.Tests/ApiIntegrationTests.cs` cleanly into the four files under `Musically.Tests/Integration/`, delete `ApiIntegrationTests.cs`, and verify `dotnet test Musically.sln --filter "FullyQualifiedName~Musically.Tests.Integration"` passes `10/10`.
2. Update `.docs/architecture/engineering-standards.md`, `.docs/architecture/architecture-decisions.md`, and `.docs/architecture/README.md` with verified relative links and exact policy tables.
3. Run whole-repo file/method size audit across `Musically.API/`, `Musically.Tests/`, and `Musically.Web/src/`.
4. Execute `./scripts/run-loadtest.sh compose standard` against rebuilt Docker Compose stack and record observed LoadTest SLA metrics in `.docs/quality/validation-baselines.md`.
5. Run full-suite verification (`dotnet build`, `dotnet test` `292/292`, `oxlint`, `vite build`/`vue-tsc`, `vitest` `59/59`), run TDD/Inspector reviews, archive via `/lfe-archivist`, and open Slice 7 PR targeting `develop` (`Refs #70`).

## Verification Strategy
- `dotnet test Musically.sln` -> `292/292` passed (`0` failed, `0` skipped, including `10/10` in `Musically.Tests.Integration.*`).
- `npm --prefix Musically.Web run lint:oxlint` -> `0` warnings/errors; `npm --prefix Musically.Web run build` -> clean; `npm --prefix Musically.Web test -- --run` -> `59/59` passed.
- `./scripts/run-loadtest.sh compose standard` -> `SLA` gate pass (`0.00%` errors, full solve/DB parity, guess p95 within baseline budget).

## Inspector Overrides
```yaml
lfe-dep-audit: false
lfe-mutation-verify: false
lfe-visual-check: false
```
