# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] — Issue `#70` (`[Card 028]`, Slice 5 next) |
| **Active Persona** | 🏛️ Architect |
| **Active Mission** | `#70` — `[Card 028] Refactor Oversized Files to .NET & Vue Best Practices (Zero Behavior Change)` (Major) |
| **Pipeline Phase** | Phase 1 — Architect, Step 1 `/lfe-architect` (Slice 5: Contracts, Music, Auth, Core Rules/State & DI Extensions) |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 7 |
| **Last Architecture Sweep** | 5 (2026-12-13) |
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
- `#70` — Refactor Oversized Files (Slice 4: Hot-Path Collaborators, Explicit FSM, Engine Deletion & Thin GameHub, 288/288 xUnit) → `.docs/quality/CHANGELOG.md` (`#70` Slice 4)
- `#70` — Refactor Oversized Files (Slice 3: Engine Kernel + 5 Edge Collaborators, 229/229 xUnit) → `.docs/quality/CHANGELOG.md` (`#70` Slice 3)
- `#70` — Refactor Oversized Files (Slice 2: 9 persistence roles + InMemoryRoomDatabase, 221/221 xUnit) → `.docs/quality/CHANGELOG.md` (`#70` Slice 2)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`