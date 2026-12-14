# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] — Issue `#103` (Slice 4) |
| **Active Persona** | Architect |
| **Active Mission** | `#103` — 4-Layer Pure N-Level Kernel (`0..3`) & Storage/Flow Separation (Major) |
| **Pipeline Phase** | Phase 1 — Architect Planning (`Slice 4: Strict 0..3 Infrastructure-Purity DAG Guards, Docs Sync & Musically.LoadTest Final Gate`) |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 16 |
| **Last Architecture Sweep** | 10 (2026-12-13) |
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
- `#76` — Microsoft Orleans Virtual Actors (`IRoomGrain` / Zero-Lock Room Grains, Slices 1–5 complete; `338/338` xUnit InMemory & Postgres 17, `64/64` Vitest, `20x50` LoadTest + `SIGKILL` recovery PASS) → `.docs/quality/CHANGELOG.md` (`#76` 2026-12-14)
- `#83` — Miscellaneous Architecture Deepening (`RoomLifecycleService` 3-way Layer `1` split & grouped `GameHubClient` domain namespaces; `312/312` xUnit, `64/64` Vitest) → `.docs/quality/CHANGELOG.md` (`#83` 2026-12-14)
- `#75` — Event-Sourced Room Timeline, Deterministic Simulation Harness & Game Tape Replay (Slices 1–5 complete; `310/310` xUnit, `64/64` Vitest, Visual Sign-off) → `.docs/quality/CHANGELOG.md` (`#75` 2026-12-14)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`