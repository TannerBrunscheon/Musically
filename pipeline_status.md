# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IDLE] |
| **Active Persona** | None |
| **Active Mission** | (none) |
| **Pipeline Phase** | Idle |
| **Coordination Files** | (none) |
| **Session Count** | 39 |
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
- `#169` — Club Pop Visual Identity Refresh (Option A: `#0E0D12` Obsidian + `#DE0F57` Electric Magenta + `#FF5C8D` accessible `.text-accent` + `#FFB800` Warm Arcade Gold + `#22C55E` Emerald; 2 stacked PRs `#181` → Slice 2; Poster Caps typography, SVG favicon, de-SaaS'd Home w/ 6-slot room-code input, `RevealBoard` variants + `Pop Snap`/wave, `PlayerPlayingPanel` shake + cooldown, locked-geometry `StageView` w/ Bottom-Center Straddle Pill Timer, unified `Game Rules` lock styling, redesigned `Stage Display` bar; `131/131` Vitest, `VISUAL-OK`) → `Musically.Web/AGENTS.md` (2026-12-29)
- `#170` — Migrate `Musically.Web` from Bootstrap 5 & Bootstrap Icons to Tailwind CSS v4 + `@lucide/vue` (4 stacked PRs `#176` → `#177` → `#179` → `#180`; Midnight Amber `@theme` tokens handed off to `#169`, zero `bi-`/`--bs-`/`bootstrap` remnants, CSS bundle `371.46 kB` → `54.74 kB` `-85%`, zero `@charset` warnings, `126/126` Vitest, `VISUAL-OK`) → `README.md`, `Musically.Web/AGENTS.md` (2026-12-29)
- `#40` — Mobile-First Player Experience Optimization Pass (single PR `feat/40-mobile-player-ux`: `viewport-fit=cover` + `interactive-widget=resizes-content`, `100dvh` + safe areas, `>= 16px` mobile inputs, `>= 44×44px` `.ms-touch-target`, fluid `clamp()` `RevealBoard` w/ wrapping words, collapsed mobile navbar, redesigned Round/Song/Score sticky header w/ Chat & Leave icons, sticky bottom guess dock, mobile chat bottom sheet, debounced `visibilitychange`/`pageshow` resync; `115/115` Vitest, `mobile-player.spec.ts`, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#40` 2026-12-21)

---

## Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`
