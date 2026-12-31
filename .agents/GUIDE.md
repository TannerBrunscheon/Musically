# LLM Agent Guide — Library-First Engineering (LFE)

> **Canonical agent-rules source.** This is the single source of truth for AI-agent behavior in an LFE repository. The active entrypoints at the repo root (`AGENTS.md`, `kilo.jsonc`) and `.agents/adapters/system_prompt.txt` are pointer stubs that reference this file — do not edit them to change agent behavior; edit *here*. Projects may declare overrides in dedicated sections (`## Brain Persona Overrides`, `## Retention Policy Overrides`, etc.); the framework respects explicit overrides only.

## 1. Mission & Scope
This project follows the **Library-First Engineering (LFE)** protocol. Every AI agent working on this repo must treat documentation as the **Single Source of Truth (SSOT)** and follow a disciplined persona-based workflow with file-based coordination.

## 2. The Agnostic Protocol
Your behavior is strictly governed by the Agnostic Core documents. Before taking any action, you **MUST** ingest the current state of the project's protocol following the strict static ingestion order defined in Step 3 of [/lfe-boot](skills/lfe-boot/SKILL.md) to maximize KV cache hits.

## 3. The Source-of-Truth Hierarchy & Boundaries

### 📁 Document Boundaries & Distributed Search (CRITICAL)
- **LLM/Agent Coordination (Internal State)**:
  - `docs/README.md` (Navigation Floor Map)
  - `README.md` in any directory with 3+ files (Shelf Indexes for local navigation — always look for these first)
  - `docs/protocol/` (Persona sub-pipelines and handoff protocol)
- **Project/Domain Development (Product)**:
  - `docs/architecture/` (Patterns, coding standards; ADRs live as numbered sections in the single canonical [`architecture-decisions.md`](../docs/architecture/architecture-decisions.md))
  - `docs/domain/` (Math and business rules SSOT)
  - `docs/quality/` (CHANGELOG, known issues, protocol debt; retention rules for these files are defined in the Retention Policy section of [`GOVERNANCE.md`](../docs/protocol/GOVERNANCE.md))
  - `docs/strategy/` (Roadmaps and goals)
  - `docs/legal/` (Compliance)
  - `docs/archive/` (Cold-tier home for retention-managed files; populated by the Hygiene sweep)

### 🔝 Conflict Resolution Hierarchy
When resolving conflicts, use this priority order:
1. **Legal & Compliance** – `docs/legal/*`
2. **Domain Logic & Math** – `docs/domain/domain-knowledge.md`
3. **Domain Language** – `docs/glossary.md`
4. **Architecture Decisions** – `docs/architecture/architecture-decisions.md`
5. **Code Implementation** – `src/**`
6. **Planning** – `.agents/plans/active_plan.md`


## 3.5 Multi-Context Handling

If `docs/domain/CONTEXT-MAP.md` exists in your project:
1. Read CONTEXT-MAP.md before declaring any glossary term.
2. When a candidate term already exists in another context, prompt the Brain to classify the relationship: **shared kernel** (same meaning), **customer/supplier** (one upstream, other downstream), **translation** (concept maps but term differs), or **separate ways** (term collision, distinct concepts).
3. Record the classification in CONTEXT-MAP.md inline. ADR if hard to reverse.

If no CONTEXT-MAP.md exists, your project is single-context. Use root `docs/glossary.md` exclusively.

## 4. The Workflow (Sub-Pipelines)
1. **Orientation**: Run `/lfe-boot` to read `.agents/pipeline_status.md`, check for interrupted sessions, and load the Protocol.
2. **Complexity Gate**: Ask the human: *"Is this a Major Architectural Change or a Minor Fix?"*
3. **Execution**: Follow the persona sub-pipelines in strict order:
   - **Architect**: `/lfe-grill-with-docs` → `/lfe-to-prd` → `/lfe-to-issues` → `/lfe-architect` → `/lfe-plan-critique` *(🛡 auto-gate: PASS / WARN / BLOCK; max 2 plan revisions)*
   - **Builder**: `/lfe-builder` → `/lfe-tdd`
   - **Inspector**: `/lfe-zoom-out` → `/lfe-inspector` *(includes Cycle Guard + Sub-Skill Dispatch — see `docs/quality/inspector-config.md`)* → `/lfe-diagnose` (if first failure)
   - **Archivist**: `/lfe-archivist` → slice loop → cleanup `.agents/plans/` → **commit, push & open PR (`develop`)** *(release rollups open `develop` → `main` PR with `CHANGELOG.md`)*
4. **Hygiene**: Scheduled every 5 sessions. Run `/lfe-hygiene` → `/lfe-improve-architecture`.
5. **Orientation Shortcut**: Run `/lfe-whats-next` at any point for instant pipeline orientation.

## 5. File-Based Coordination (CRITICAL)
**Every skill reads its input from a coordination file in `.agents/plans/`, NOT from conversation context.** This prevents context window information loss between steps. The frontmatter schema and full registry live in [`COORDINATION_FILES.md`](../docs/protocol/COORDINATION_FILES.md).

| Step | Reads | Writes |
|---|---|---|
| `/lfe-grill-with-docs` | Conversation | `.agents/plans/01_grill_summary.md` |
| `/lfe-to-prd` | `01_grill_summary.md` | `.agents/plans/02_prd.md` |
| `/lfe-to-issues` | `02_prd.md` | `.agents/plans/03_slices.md` |
| `/lfe-architect` | `03_slices.md` | `.agents/plans/<issue>[-s<N>]/active_plan.md` |
| `/lfe-plan-critique` | `active_plan.md`, `02_prd.md`, `03_slices.md`, `docs/` | `.agents/plans/<issue>[-s<N>]/plan_critique.md` *(verdict: PASS / WARN / BLOCK)* |
| `/lfe-builder` | `active_plan.md` *(plus `diagnosis_report.md` on retry after failed inspection)* | Production code + `.agents/plans/<issue>[-s<N>]/builder_done.md` |
| `/lfe-tdd` | `active_plan.md` + `builder_done.md` | `.agents/plans/tdd_report.md` |
| `/lfe-security-check` *(opt-in sub-skill)* | `builder_done.md`, changed files | `.agents/plans/checks/security_findings.md` |
| `/lfe-perf-check` *(opt-in sub-skill)* | `builder_done.md`, changed files | `.agents/plans/checks/perf_findings.md` |
| `/lfe-complexity-check` *(opt-in sub-skill)* | `builder_done.md`, changed files | `.agents/plans/checks/complexity_findings.md` |
| `/lfe-dep-audit` *(opt-in sub-skill)* | `builder_done.md`, manifest files | `.agents/plans/checks/dep_findings.md` |
| `/lfe-mutation-verify` *(opt-in sub-skill)* | `builder_done.md`, impl + test files | `.agents/plans/checks/mutation_findings.md` |
| `/lfe-visual-check` *(opt-in sub-skill; auto-armed by the Visual Floor on a UI-file touch)* | `builder_done.md`, changed UI files, `active_plan.md` `## UI Surface` | `.agents/plans/checks/visual_findings.md` |
| `/lfe-inspector` | `tdd_report.md` + `.agents/plans/checks/*.md` *(or `PROTOCOL_DEBT.md` after LFE-FORCE)* | `.agents/plans/critique.md` then `.agents/plans/inspection_report.md` |
| `/lfe-diagnose` *(conditional, 1st failure only)* | Failing behavior + `tdd_report.md` | `.agents/plans/diagnosis_report.md` |
| `/lfe-hygiene` *(every 5 sessions)* | Full repo | `.agents/plans/hygiene_report.md` |
| `/lfe-archivist` | `inspection_report.md` | Updated docs, CHANGELOG, .agents/pipeline_status.md |


Coordination files are archived/deleted ONLY by the Archivist when the mission is complete (or by the Hygiene sub-pipeline for `hygiene_report.md`). If a session crashes, the files remain for recovery.

## 6. Session Recovery
If coordination files exist in `.agents/plans/` but `.agents/pipeline_status.md` does not show mission complete, the session was interrupted. The agent must:
1. Read `.agents/pipeline_status.md` for the last known state
2. Scan `.agents/plans/` for which coordination files exist
3. Resume from the next step after the last written file

## 7. Bootstrapping
Every session must begin with the `/lfe-boot` command to ensure the agent is fully oriented to the current project state and can detect interrupted sessions.

## 8. Communication Protocol (Context Window Efficiency)
To preserve the context window, all AI agents are instructed via their system adapters to use extreme brevity (zero pleasantries, minimal output).
- **Detailed Answers**: When a detailed explanation or long answer is necessary, DO NOT output it into the chat. Instead, write the detailed response to a Markdown file and simply reply in the chat with a link to the file.
  - *Compliance*: Use `.agents/plans/` for coordination files and transient analysis. Use `docs/` ONLY for permanent, verified project knowledge.
- **Exception (The Grill Phase)**: During the Architect's planning phase (or when using `/lfe-grill-with-docs`), the agent MUST ask necessary probing questions. Even then, questions must be direct and strictly focused on resolving design dependencies.

## 8.6 The Brain Persona

The human reviewer is a first-class persona — 🫵 **The Brain — You**. The Brain is not an implicit reviewer; the framework defines a contract and Definition of Done for them, identical in shape to the AI personas. See [`PERSONAS.md`](../docs/protocol/PERSONAS.md) for the full contract (universal-at-every-gate invariants, per-gate acceptance criteria, mission-level DoD).

Project-specific overrides go under `## Brain Persona Overrides` in this file. Framework respects explicit overrides only — never implicit ones.

## 8.7 Self-Measurement

The agnostic core keeps **no self-measurement log**. An earlier per-session token-cost tracker was retired: it recorded agent self-estimates — not measurements — and so promised drift detection it could not honestly deliver. Adopters who want real cost telemetry should source it from their platform's billing/usage surfaces; platform distributions of LFE may add measured quality signals on top of the protocol. For example, the **Claude-LFE** distribution ships a skill-accuracy harness that grades each reasoning skill (security / perf / complexity / mutation + plan-critique) against a fixture corpus with a deterministic grader and renders a catch-rate / false-positive scorecard — measured reliability that lives at the distribution layer, not in the agnostic core.

## 8.8 Skill Invocation Authority (CRITICAL)

Skills are **dispatched by the framework**, not by the Brain. Each persona's sub-pipeline (or another skill via chaining) is responsible for invoking the next skill at the right moment, reading the coordination file the previous step left behind. The Brain interacts with you in natural-language intent ("build X", "fix Y", "is this safe?") and at the explicit human-approval gates — they do not type implementation skills directly.

**Brain-typeable skills** (the only ones a human may invoke directly):
| Skill | When |
|---|---|
| `/lfe-boot` | Start or resume any session — always the first thing |
| `/lfe-whats-next` | Re-orient when lost |
| `/lfe-scout` | Declare a Minor Fix at the Complexity Gate |
| `/lfe-extract-domain` | Restart Day 0 discovery |
| `LFE-FORCE` | Emergency break-glass keyword (not a slash command) |

**Agent-only skills** (the framework dispatches these from within the assembly line): every other skill in §9 below — Architect sub-pipeline (`/lfe-grill-with-docs`, `/lfe-to-prd`, `/lfe-to-issues`, `/lfe-architect`, `/lfe-plan-critique`), Builder sub-pipeline (`/lfe-builder`, `/lfe-tdd`), Inspector sub-pipeline (`/lfe-zoom-out`, `/lfe-inspector`, `/lfe-diagnose`), all Inspector specialist sub-skills (`/lfe-security-check`, `/lfe-perf-check`, `/lfe-complexity-check`, `/lfe-dep-audit`, `/lfe-mutation-verify`, `/lfe-visual-check`), Archivist (`/lfe-archivist`), Hygiene (`/lfe-hygiene`, `/lfe-improve-architecture`).

**Refusal protocol**: if the Brain types an agent-only skill out of sequence — `/lfe-builder` with no approved plan, an Inspector sub-skill outside dispatch context, `/lfe-archivist` with no `inspection_report.md` — refuse and route them through the assembly line. Respond with: *"This skill is dispatched by the framework, not invoked manually. Tell me what you want to accomplish and I'll run the correct sub-pipeline."*

**Why this rule exists**: the assembly line's guarantees (crash recovery, no-drift, file-based handoff) depend on every skill reading a coordination file the previous step wrote in the correct order. A skill invoked out of sequence reads stale or absent inputs, produces orphaned artifacts in `.agents/plans/`, and breaks the next `/lfe-boot`'s ability to resume. Manual invocation of internal skills is the single biggest way users accidentally corrupt LFE's state.

## 8.9 Drift-Resistance Disciplines

The framework relies on **agent discipline**, not a runtime sandbox. A family of self-enforced gates keeps off-pipeline drift visible and deliberate — git posture, boot precondition, scout boundary, persona transition, no-mission, mission-aware Authorized Scope, and the visual floor. The agent self-enforces each and surfaces every bypass openly, routing it through `/lfe-scout` (minor fix) or `LFE-FORCE` (emergency). The full set, with the honest-ceiling doctrine (speed-bumps + loudness, not containment), is the **Discipline Gates** section of [`GOVERNANCE.md`](../docs/protocol/GOVERNANCE.md); a platform distribution may mechanize them as runtime hooks (see [`INDUSTRY_STANDARDS.md`](../docs/protocol/INDUSTRY_STANDARDS.md) §6).

## 9. Available Skills (24)
| Skill | Phase | Purpose |
|---|---|---|
| `/lfe-boot` | 0 | Session bootstrap and recovery |
| `/lfe-scout` | 0.5 | Minor fixes (max 3 files) |
| `/lfe-grill-with-docs` | 1.1 | Deep alignment interview + docs/glossary.md updates |
| `/lfe-to-prd` | 1.2 | PRD synthesis from grill output |
| `/lfe-to-issues` | 1.3 | Vertical slice breakdown |
| `/lfe-architect` | 1.4 | Implementation plan for current slice |
| `/lfe-plan-critique` | 1.5 | Pre-build 5-lens plan critique (AC, test feasibility, domain, structural, coherence) |
| `/lfe-builder` | 2.1 | Code implementation |
| `/lfe-tdd` | 2.2 | Red-green-refactor quality pass |
| `/lfe-zoom-out` | 3.1 | System context for unfamiliar code |
| `/lfe-inspector` | 3.2 | Verification against domain truth (with Cycle Guard + sub-skill dispatch) |
| `/lfe-security-check` | 3.2.a | Inspector sub-skill — OWASP Top-10 prompt analysis |
| `/lfe-perf-check` | 3.2.b | Inspector sub-skill — performance anti-pattern analysis |
| `/lfe-complexity-check` | 3.2.c | Inspector sub-skill — cyclomatic/cognitive complexity |
| `/lfe-dep-audit` | 3.2.d | Inspector sub-skill — dependency manifest review + Brain-run audit instruction |
| `/lfe-mutation-verify` | 3.2.e | Inspector sub-skill — prompt-based mutation reasoning for test quality |
| `/lfe-visual-check` | 3.2.f | Inspector sub-skill — render the changed UI surface for a human visual sign-off (auto-armed by the Visual Floor) |
| `/lfe-diagnose` | 3.3 | Bug diagnosis loop (conditional, 1st failure only) |
| `/lfe-archivist` | 4.1 | Documentation sync and cleanup |
| `/lfe-hygiene` | 5.1 | Structural audit |
| `/lfe-improve-architecture` | 5.2 | Deep module extraction |
| `/lfe-extract-domain` | Any | Domain knowledge rescue |
| `/lfe-whats-next` | Any | Pipeline navigation |
| `/lfe-github-project` | Utility | GitHub Issues & native Issue Board sync via `.agents/scripts/gh_project.py` |

## 10. Project-Specific Bindings (Musically)

- **Source of Truth:** [`docs/glossary.md`](../docs/glossary.md), [`docs/domain/domain-knowledge.md`](../docs/domain/domain-knowledge.md), [`docs/domain/signalr-hub.md`](../docs/domain/signalr-hub.md), [`docs/domain/http-endpoints.md`](../docs/domain/http-endpoints.md), plus sub-project rules in [`Musically.API/AGENTS.md`](../Musically.API/AGENTS.md), [`Musically.Web/AGENTS.md`](../Musically.Web/AGENTS.md), and [`Musically.Database/README.md`](../Musically.Database/README.md).
- **Logic Sovereignty:** Pure game calculations (`TitleSanitizer`, `RevealSchedule`, `GuessMatcher`, `ScoreCalculator`, `RoomRuntimeState`, `maskUtils.ts`, `scoreboardReveal.ts`) execute in memory with zero DB/HTTP I/O (`Musically.API/Game/**`, `Musically.Web/src/utils/**`) and unit coverage in `Musically.Tests/` and `Musically.Web/src/__tests__/`.
- **Domain / Boundary Separation:** Game mechanics sit behind `GameHub`, `Controllers/`, `RoomStateStore`, `IMusicProvider`, and Vue 3 stage panels (`Host*Panel.vue`, `Player*Panel.vue`). Active ticks/guesses acquire per-room `SemaphoreSlim(1, 1)` and keep broadcasts `< 1 KB` (`< 4 KB` capped Top-15 summaries) over shared-channel `PostgreSignalR` (`numReplicas = 1`).
- **GitHub Issue Board Integration:** Active work items live on the **`TannerBrunscheon/Musically` Issue Board** (`Todo`, `In progress`, `In review`, `Done`). Use `python3 .agents/scripts/gh_project.py` (`board`, `view`, `move`, `create`, `sync-slices`, `release-rollup`):
  1. When starting work on `#<num>` (Boot / Architect / Scout / Builder), create a clean **work branch** off `origin/develop` with `git checkout -b <branch> origin/develop` (or stack on an unmerged prior slice branch for multi-slice issues) and set `#<num>` -> **`In progress`** (`move <num> --status in-progress`). Branches are not linked to issues via `gh issue develop`; the issue↔PR link is established at PR time with `Refs #<num>`.
  2. Every completed LFE pipeline (`/lfe-archivist` or `/lfe-scout`) delivers a committed, pushed branch and opens a **PR targeting `develop`** (`Refs #<num>`, never `Closes`).
  3. Merging into `develop` triggers [`.github/workflows/issue-lifecycle.yml`](../.github/workflows/issue-lifecycle.yml) to move included issues -> **`In review`** (`status:in-test`).
  4. Rolling `In review` work from `develop` -> `main` with a `CHANGELOG.md` release entry (`release-rollup` + `Closes #<num>`) closes all included issues and moves native status -> **`Done`**.

### Normalized GitHub & LFE Conventions

- **Issue Labels (one primary per issue):** `feature` (user-facing functionality), `refactor` (structural, zero behavior change), `core` (foundational platform/shared runtime), `chore` (tooling, CI/CD, `docs/`, dependency bumps).
- **Branch Naming:** `<type>/<issue>[-s<N>]-<short-kebab-description>`. Multi-slice issues: `refactor/70-s6-web-audio-hub`. Single-PR issues: `feat/75-event-sourced-timeline`, `core/76-orleans-clustering`, `chore/81-normalize-pr-template`.
- **PR Titles:** `lfe-archivist` formats per the issue label — `feat: <summary> (#<issue>[-s<N>])`, `refactor(<area>/<project>): <summary> (#<issue>[-s<N>])`, `core(<area>/<project>): <summary> (#<issue>[-s<N>])`, `Bump <package> from <old> to <new>` (chore deps), `chore(<area>/<project>): <summary> (#<issue>[-s<N>])` (chore non-deps) — and passes `--label <type>` to `gh pr create`.
- **PR-to-Issue Linkage:** ALL PRs targeting `develop` use `Refs #<issue>` (intermediate slices AND single-PR issues). Only `develop` → `main` release rollup PRs use `Closes #<issue>`.
- **Visual Sign-off:** `VISUAL-OK <ISO-8601-timestamp>` is required in the PR body whenever UI/UXX files are modifed (`lfe-visual-check` auto-arms on the Visual Floor). Non-visual slices record `N/A`.
- **Slice-Tracker Comments:** When `lfe-architect` decomposes an issue into slices, it posts a `<!-- lfe-slice-tracker -->` checklist comment on `#<issue>`. When `lfe-archivist` opens a PR for `#<issue>-s<N>`, it locates that comment, checks off the slice, appends the PR number, and patches the comment via `gh api`.
- **Scratch Plans:** Active execution plans live under `.agents/plans/<issue>[-s<N>]/` and are deleted by `lfe-archivist` during closeout.

- **Production Isolation & Safety Hook:** All dev/verification runs in local Docker Compose (`infra/docker/docker-compose.yaml`) or Railway `test`. Never mutate Railway `production` without explicit human confirmation. [`.agents/hooks.json`](hooks.json) enforces [`.agents/scripts/pre-tool-guard.py`](scripts/pre-tool-guard.py).
- **Browser E2E & Dev Auth Boundary:** Playwright E2E tests live in `Musically.Web/e2e/` (`npm --prefix Musically.Web run test:e2e`) and execute in [`.github/workflows/e2e.yml`](../.github/workflows/e2e.yml) against Docker Compose booted with `ENABLE_DEV_LOGIN=true`. The helper endpoint `POST /api/dev/auth/login` is strictly dual-gated (`IsDevelopment() || IsEnvironment("Testing")` **and** `Auth:EnableDevLogin == true`), returns `404` everywhere else, and must **never** be enabled on Railway `test` or `production`. New major user-facing journeys must include or update a Playwright spec using `e2e-<suffix>` isolation, zero-5xx/console-error checks, dark-mode WCAG contrast assertions, and full leaderboard verification.

### Stack-Specific Global Skill Bindings (`~/.agents/skills/`)

When a slice or task touches the paths below, load and apply the corresponding global specialist skill (`~/.agents/skills/<name>/SKILL.md`) alongside LFE's workflow skills:

| Scope / Trigger | Required Global Skill | Applied By |
| :--- | :--- | :--- |
| `Musically.Web/src/**/*.vue`, `composables/*.ts` | `vue-best-practices` *(+ core references)* | Architect, Builder, Inspector |
| `Musically.API/**`, `Musically.Tests/**` | `dotnet-backend` | Architect, Builder, Inspector |
| `Musically.Database/migrations/**` | `postgres-best-practices` | Architect, Builder |
| `lfe-visual-check` / browser verification | `webapp-testing`, `playwright-skill` | Inspector |
| `lfe-diagnose` *(1st inspection failure)* | `systematic-debugging` | Diagnose / Builder |

### Enforcement bindings

- **Authorized Scope (mission-aware write lane).** While a mission is IN-FLIGHT, the `.agents/pipeline_status.md` entrance card may carry an `Authorized Scope` row naming extra path globs a persona may write outside its normal lane. The Archivist resets it to `(none)` at mission close. An `Authorized Scope` never grants a non-Builder persona write access to product code (`Musically.API/**`, `Musically.Web/**`, `Musically.Database/**`) — `LFE-FORCE` remains the only path to patch product code outside Builder. Honest ceiling: see Discipline Gates in [`GOVERNANCE.md`](../docs/protocol/GOVERNANCE.md).
