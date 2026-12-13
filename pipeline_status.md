# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] — Issue `#70` (`[Card 028]`, Slice 1 closed). Slice 1 characterization oracle baselines frozen in `.docs/quality/validation-baselines.md`. 6 slices remain. |
| **Active Persona** | 📐 Architect |
| **Active Mission** | `#70` — `[Card 028] Refactor Oversized Files to .NET & Vue Best Practices (Zero Behavior Change)` (Major) |
| **Pipeline Phase** | Phase 2 — Architect (Slice 2 planning pending) |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬚  plan_critique ⬚  build ⬚  tdd ⬚  critique ⬚  inspect ⬚ |
| **Session Count** | 5 |
| **Last Architecture Sweep** | 0 (baseline initialized 2026-12-06) |
| **Authorized Scope** | (none) — reset cleanly at mission close (`LLM_AGENT_GUIDE.md` §10) |

---

## 🎯 Current Mission
> *"**Musically Domain Loaded.** Product specs, SignalR/HTTP contracts, ADRs, and Railway/testing runbooks are active in `.docs/`, and GitHub Issue Board tracking is wired via `.agents/scripts/gh_project.py`. Start your next session with `/lfe-boot`."*

### 📋 Active Constraints
1. **Docs-First:** `.docs/` and `CONTEXT.md` are the Single Source of Truth.
2. **Hot-Path Discipline:** Zero synchronous DB I/O on SignalR hot path; `SemaphoreSlim(1, 1)` room locks; `< 1 KB` delta payloads.
3. **No Cowboy Coding:** Major changes run Architect -> Builder -> Inspector -> Archivist; minor fixes (max 3 files) route via `/lfe-scout`.
4. **GitHub Issue Board Sync:** Reference `#<issue>` (`Refs #<issue>` on `develop`; `Closes #<issue>` on `main`) and sync statuses via `.agents/scripts/gh_project.py`.
5. **Skill Authority:** Brain types `/lfe-boot`, `/lfe-whats-next`, `/lfe-scout`, `/lfe-extract-domain`, or `LFE-FORCE`.

## 📜 Recent Missions (max 3 — full history: [.docs/quality/CHANGELOG.md](.docs/quality/CHANGELOG.md) → [.docs/archive/changelog-history.md](.docs/archive/changelog-history.md))
- `#70` — Refactor Oversized Files (Slice 1: characterization oracle + wire-contract snapshots, 218/218 tests) → `.docs/quality/CHANGELOG.md` (`#70` Slice 1)
- `#38` — Room & Round Options Panel (`Settings` tab, Lobby ScoringMode lock, End Song Early, Reveal Speed sync & V10 persistence) → `.docs/quality/CHANGELOG.md` (`#38`)
- `#37` — Separate Host Admin Console, Read-Only Stage Display, Queue Editor & Live Moderation (Slices 1–3 Complete) → `.docs/quality/CHANGELOG.md` (`#37`)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`