# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [MISSION COMPLETE] — Issue `#37` (`[Card 016]`) complete across Slices 1–3 (`In Test`); ready for next mission via `/lfe-boot`. |
| **Active Persona** | 🏛️ Archivist |
| **Active Mission** | (none) — `#37` closed; next candidates: `#38`, `#48`, `#49`, `#43` on GitHub Project #1 |
| **Pipeline Phase** | Idle (between missions) |
| **Coordination Files** | 01 ⬜  02 ⬜  03 ⬜  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 3 |
| **Last Architecture Sweep** | 0 (baseline initialized 2026-12-06) |
| **Authorized Scope** | (none) — widened only while a mission is in-flight; reset to (none) at close (`LLM_AGENT_GUIDE.md` §10) |

---

## 🎯 Current Mission
> *"**Musically Domain Loaded.** Product specs, SignalR/HTTP contracts, ADRs, and Railway/testing runbooks are active in `.docs/`, and GitHub Project #1 tracking is wired via `.agents/scripts/gh_project.py`. Start your next session with `/lfe-boot`."*

### 📋 Active Constraints
1. **Docs-First:** `.docs/` and `CONTEXT.md` are the Single Source of Truth.
2. **Hot-Path Discipline:** Zero synchronous DB I/O on SignalR hot path; `SemaphoreSlim(1, 1)` room locks; `< 1 KB` delta payloads.
3. **No Cowboy Coding:** Major changes run Architect -> Builder -> Inspector -> Archivist; minor fixes (max 3 files) route via `/lfe-scout`.
4. **GitHub Project #1 Sync:** Reference `#<issue>` (`Refs #<issue>` on `develop`; `Closes #<issue>` on `main`) and sync columns via `.agents/scripts/gh_project.py`.
5. **Skill Authority:** Brain types `/lfe-boot`, `/lfe-whats-next`, `/lfe-scout`, `/lfe-extract-domain`, or `LFE-FORCE`.

## 📜 Recent Missions (max 3 — full history: [.docs/quality/CHANGELOG.md](.docs/quality/CHANGELOG.md) → [.docs/archive/changelog-history.md](.docs/archive/changelog-history.md))
- `#37` — Separate Host Admin Console, Read-Only Stage Display, Queue Editor & Live Moderation (Slices 1–3 Complete) → `.docs/quality/CHANGELOG.md` (`#37`)
- `#36 / PR #45` — `Game -> GameRound -> Song` hierarchy + Vue 3 component/composable decomposition (merged to `develop`) → `.docs/quality/CHANGELOG.md` (`#36 / PR #45`)

---

## 🧭 Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Project #1](https://github.com/users/TannerBrunscheon/projects/1)
- **What's Next:** Run `/lfe-whats-next`
