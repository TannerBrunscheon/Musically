# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [ACTIVE] |
| **Active Persona** | Architect |
| **Active Mission** | `#166` — Retire InMemory Persistence Mirrors & Trim Write-Only Relational Projections (`refactor/166-retire-inmemory-projections`) |
| **Pipeline Phase** | Builder & verification complete — ready for commit/PR |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬜  plan_critique ⬜  build ✅  tdd ✅  critique ⬜  inspect ⬜ |
| **Session Count** | 37 |
| **Last Architecture Sweep** | 37 (2026-12-21) |
| **Authorized Scope** | `Musically.API/Persistence/**`, `Musically.API/DependencyInjection/**`, `Musically.API/Program.cs`, `Musically.API/Game/State/Projections/RoomRelationalProjection.cs`, `Musically.Database/migrations/V16__drop_rounds_playback_columns.sql`, `Musically.Tests/**`, `.docs/architecture/**` |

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
- `#40` — Mobile-First Player Experience Optimization Pass (single PR `feat/40-mobile-player-ux`: `viewport-fit=cover` + `interactive-widget=resizes-content`, `100dvh` + safe areas, `>= 16px` mobile inputs, `>= 44×44px` `.ms-touch-target`, fluid `clamp()` `RevealBoard` w/ wrapping words, collapsed mobile navbar, redesigned Round/Song/Score sticky header w/ Chat & Leave icons, sticky bottom guess dock, mobile chat bottom sheet, debounced `visibilitychange`/`pageshow` resync; `115/115` Vitest, `mobile-player.spec.ts`, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#40` 2026-12-21)
- `#91` — WCAG 2.2 AA Accessibility Audit, Dark-Theme Dividers & Hygiene Sweep 37 (single PR `chore/91-wcag-accessibility-audit`: `#b5c1d6` `text-secondary` contrast, global `.border-secondary-subtle` → `var(--ms-border)`, `Create a Game` headings & semantic `role="group"`, skip-to-content link, `:focus-visible` rings, `prefers-reduced-motion`, `aria-live` alerts, Escape-to-close modal, `CHANGELOG` rollover `#92/#49/#48`, `## Index` headers; `109/109` Vitest) → `.docs/quality/CHANGELOG.md` (`#91` 2026-12-21)
- `#122` — Season Management (single PR `feat/122-season-management`: `V15` schema, opt-in `SeasonsEnabled = false` in dedicated `Seasons` tab on `/leagues/:slug/manage`, pure `SeasonRulesNormalizer` & `SeasonStandingsCalculator`, `ISeasonStore` Postgres + InMemory, reversible Void/Restore excluding from standings & `Regular` window, atomic archive + `season_champions`, `Season History` tab, `/profile` `Season Trophies`; `39/39` xUnit, `109/109` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#122` 2026-12-21)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`