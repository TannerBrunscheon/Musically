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
| **Session Count** | 38 |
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
- `#170` — Migrate `Musically.Web` from Bootstrap 5 & Bootstrap Icons to Tailwind CSS v4 + `@lucide/vue` (4 stacked PRs `#176` → `#177` → `#179` → Slice 4; Midnight Amber `@theme` tokens handed off to `#169`, zero `bi-`/`--bs-`/`bootstrap` remnants, CSS bundle `371.46 kB` → `54.74 kB` `-85%`, zero `@charset` warnings, `126/126` Vitest, `VISUAL-OK`) → `README.md`, `Musically.Web/AGENTS.md` (2026-12-29)
- `#40` — Mobile-First Player Experience Optimization Pass (single PR `feat/40-mobile-player-ux`: `viewport-fit=cover` + `interactive-widget=resizes-content`, `100dvh` + safe areas, `>= 16px` mobile inputs, `>= 44×44px` `.ms-touch-target`, fluid `clamp()` `RevealBoard` w/ wrapping words, collapsed mobile navbar, redesigned Round/Song/Score sticky header w/ Chat & Leave icons, sticky bottom guess dock, mobile chat bottom sheet, debounced `visibilitychange`/`pageshow` resync; `115/115` Vitest, `mobile-player.spec.ts`, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#40` 2026-12-21)
- `#91` — WCAG 2.2 AA Accessibility Audit, Dark-Theme Dividers & Hygiene Sweep 37 (single PR `chore/91-wcag-accessibility-audit`: `#b5c1d6` `text-secondary` contrast, global `.border-secondary-subtle` → `var(--ms-border)`, `Create a Game` headings & semantic `role="group"`, skip-to-content link, `:focus-visible` rings, `prefers-reduced-motion`, `aria-live` alerts, Escape-to-close modal, `CHANGELOG` rollover `#92/#49/#48`, `## Index` headers; `109/109` Vitest) → `.docs/quality/CHANGELOG.md` (`#91` 2026-12-21)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`