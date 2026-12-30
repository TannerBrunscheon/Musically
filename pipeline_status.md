# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] |
| **Active Persona** | Architect |
| **Active Mission** | #191 — Improve Host Setup, Game Rules, Show Controls & League Settings UX (Slice 2/2) |
| **Pipeline Phase** | Phase 1 — Architect (Slice 1 PR open; awaiting Brain approval of Slice 2 plan) |
| **Coordination Files** | 01_grill_summary.md, 02_prd.md, 03_slices.md, branch_prep.md, 191-s2/active_plan.md |
| **Session Count** | 41 |
| **Last Architecture Sweep** | 37 (2026-12-21) |
| **Authorized Scope** | `(none)` |

---

## 🎯 Current Mission
> *"**Musically Domain Loaded.** Product specs, SignalR/HTTP contracts, ADRs, and Railway/testing runbooks are active in `.docs/`, and GitHub Issue Board tracking is wired via `.agents/scripts/gh_project.py`. Start your next session with `/lfe-boot`."*

### 📋 Active Constraints
1. **Docs-First:** `.docs/` and `CONTEXT.md` are the Single Source of Truth.
2. **Hot-Path Discipline:** Zero synchronous DB I/O on SignalR hot path; lock-free Orleans `IRoomGrain` actor turns; `< 1 KB` delta payloads.
3. **No Cowboy Coding:** Major changes run Architect -> Builder -> Inspector -> Archivist; minor fixes (max 3 files) route via `/lfe-scout`.
4. **GitHub Issue Board Sync:** Reference `#<issue>` (`Refs #<issue>` on `develop`; `Closes #<issue>` on `main`) and sync statuses via `.agents/scripts/gh_project.py`.
5. **Skill Authority:** Brain types `/lfe-boot`, `/lfe-whats-next`, `/lfe-scout`, `/lfe-extract-domain`, or `LFE-FORCE`.

## 📜 Recent Missions (max 3 — full history: [.docs/quality/CHANGELOG.md](.docs/quality/CHANGELOG.md) → [.docs/archive/changelog-history.md](.docs/archive/changelog-history.md))
- `#189` — De-AI-ify `Musically.Web` Copy & Unify Secondary Views with Club Pop (`feat/189-club-pop-copy-unification`: scrubbed `Logto`/`SignalR`/`CountsTowardStandings`/`/stage`/`/{slug}` & LLM filler copy, extracted shared 6-slot `RoomCodeInput.vue` w/ focus & forced-colors styles, Club Pop `.cp-poster` gates & lobby/buffering states, flattened `ProfileView` w/ `Match Wins` hero & `PlayerSummaryPanel`, trimmed decorative icons, unified `cp-mono` numerals; `135/135` Vitest, `VISUAL-OK`) → `Musically.Web/src/` (2026-12-30)
- `#185` — Frontend CSS Cleanup & Modularization (`refactor/185-css-cleanup`: `@layer base`/`@layer components`, `@theme` token unification w/ `--color-border*`, dead-selector pruning, `reveal-board.css` extracted, `host.css` deleted, 7 SFC `<style scoped>` co-locations, top-level `@keyframes`, global CSS `1,451` → `1,062` lines, `133/133` Vitest, `VISUAL-OK`) → `Musically.Web/src/styles/` (2026-12-30)
- `#169` — Club Pop Visual Identity Refresh (Option A: `#0E0D12` Obsidian + `#DE0F57` Electric Magenta + `#FF5C8D` accessible `.text-accent` + `#FFB800` Warm Arcade Gold + `#22C55E` Emerald; 2 stacked PRs `#181` → Slice 2; Poster Caps typography, SVG favicon, de-SaaS'd Home w/ 6-slot room-code input, `RevealBoard` variants + `Pop Snap`/wave, `PlayerPlayingPanel` shake + cooldown, locked-geometry `StageView` w/ Bottom-Center Straddle Pill Timer, unified `Game Rules` lock styling, redesigned `Stage Display` bar; `131/131` Vitest, `VISUAL-OK`) → `Musically.Web/AGENTS.md` (2026-12-29)

---

## Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`
