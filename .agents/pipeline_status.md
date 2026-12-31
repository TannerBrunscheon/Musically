# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IDLE] |
| **Active Persona** | None |
| **Active Mission** | (none) |
| **Pipeline Phase** | Idle |
| **Coordination Files** | (none) |
| **Session Count** | 42 |
| **Last Architecture Sweep** | 37 (2026-12-21) |
| **Authorized Scope** | `(none)` |

---

## 🎯 Current Mission
> *"**Musically Domain Loaded.** Product specs, SignalR/HTTP contracts, ADRs, and Railway/testing runbooks are active in `docs/`, and GitHub Issue Board tracking is wired via `.agents/scripts/gh_project.py`. Start your next session with `/lfe-boot`."*

### 📋 Active Constraints
1. **Docs-First:** `docs/` and `docs/glossary.md` are the Single Source of Truth.
2. **Hot-Path Discipline:** Zero synchronous DB I/O on SignalR hot path; lock-free Orleans `IRoomGrain` actor turns; `< 1 KB` delta payloads.
3. **No Cowboy Coding:** Major changes run Architect -> Builder -> Inspector -> Archivist; minor fixes (max 3 files) route via `/lfe-scout`.
4. **GitHub Issue Board Sync:** Reference `#<issue>` (`Refs #<issue>` on `develop`; `Closes #<issue>` on `main`) and sync statuses via `.agents/scripts/gh_project.py`.
5. **Skill Authority:** Brain types `/lfe-boot`, `/lfe-whats-next`, `/lfe-scout`, `/lfe-extract-domain`, or `LFE-FORCE`.

## 📜 Recent Missions (max 3 — full history: [docs/quality/CHANGELOG.md](../docs/quality/CHANGELOG.md) → [docs/archive/changelog-history.md](../docs/archive/changelog-history.md))
- `#191` — Improve Host Setup, Game Rules, Show Controls & League Settings UX (2 stacked PRs: shared `SegmentedControl` & `UnsavedChangesBar`, 3-way Host split `Tonight's Show` / `Game Rules` / `Show Controls` + live `Show Team Members on Stage` + Lobby `Event Title` + header `Rejoin`, League Settings `ms-switch`/pills/hidden Regular sub-fields/floating save/single-card Default Rules, progressive disclosure w/ tweak badge & Reset, seconds cooldown, live SVG decay sparkline, interactive `"Don't Stop Me Now"` reveal preview; `142/142` Vitest, `VISUAL-OK`) → `Musically.Web/AGENTS.md` (2026-12-30)
- `#189` — De-AI-ify `Musically.Web` Copy & Unify Secondary Views with Club Pop (`feat/189-club-pop-copy-unification`: scrubbed `Logto`/`SignalR`/`CountsTowardStandings`/`/stage`/`/{slug}` & LLM filler copy, extracted shared 6-slot `RoomCodeInput.vue` w/ focus & forced-colors styles, Club Pop `.cp-poster` gates & lobby/buffering states, flattened `ProfileView` w/ `Match Wins` hero & `PlayerSummaryPanel`, trimmed decorative icons, unified `cp-mono` numerals; `135/135` Vitest, `VISUAL-OK`) → `Musically.Web/src/` (2026-12-30)
- `#185` — Frontend CSS Cleanup & Modularization (`refactor/185-css-cleanup`: `@layer base`/`@layer components`, `@theme` token unification w/ `--color-border*`, dead-selector pruning, `reveal-board.css` extracted, `host.css` deleted, 7 SFC `<style scoped>` co-locations, top-level `@keyframes`, global CSS `1,451` → `1,062` lines, `133/133` Vitest, `VISUAL-OK`) → `Musically.Web/src/styles/` (2026-12-30)

---

## Navigation
- **Floor Map:** [docs/README.md](../docs/README.md)
- **Domain Glossary:** [docs/glossary.md](../docs/glossary.md)
- **User Manual:** [docs/user-manual.md](../docs/user-manual.md)
- **Roadmap & Issues:** [docs/strategy/roadmap.md](../docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`
