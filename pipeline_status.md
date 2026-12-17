# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] |
| **Active Persona** | Architect |
| **Active Mission** | `#123` — Event & Snapshot Schema Versioning, Replay Compatibility & Legacy Adapter Cleanup |
| **Pipeline Phase** | Phase 4 — Slice 3 closed (Archivist; PR targeting `develop`, stacked on `#125`). Slice 4 — Engine Projection Split, Group Boundary & Pre-Orleans Test Alignment — ready for Architect planning. Gate: `349/349` in-memory, `21/21` DAG+serializer, `69/69` Vitest, smoke `14/14`, AC4 audit 0; deferrals N1–N4 carried to Slice 5 Deferral Sweep. |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 23 |
| **Last Architecture Sweep** | 16 (2026-12-14) |
| **Authorized Scope** | `.docs/**`, `CONTEXT.md`, `.plans/**`, `pipeline_status.md` |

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
- `#43` — Stuck & Abandoned Room Cleanup, Host End/Abandon, TTL Eviction & Layer 3 Mutation Guard (Slices 1–4 complete; Layer `1`/`2` `RecordAndApplyEvent` IL guard, uniform `* -> Finished`, `5m` Buffering skip / `1h` Paused & Summary / `3h` Lobby, proactive `/host` banner + `CloseOpenHostRoom` / `ReplaceAndCreateGameRoom`, `65m`/`3h` recovery; `352/352` xUnit, `69/69` Vitest, Visual Sign-off `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#43` 2026-12-14)
- `#103` — 4-Layer Pure N-Level Kernel (`0..3`) & Storage/Flow Separation (`ADR 11` Accepted, Reactive `RoomEvent` Projector, Edge `Gateways/`, Slices 1–4 complete; `339/339` xUnit InMemory & Postgres 17, `64/64` Vitest, `20x50` LoadTest + `SIGKILL` recovery PASS) → `.docs/quality/CHANGELOG.md` (`#103` 2026-12-14)
- `#76` — Microsoft Orleans Virtual Actors (`IRoomGrain` / Zero-Lock Room Grains, Slices 1–5 complete; `338/338` xUnit InMemory & Postgres 17, `64/64` Vitest, `20x50` LoadTest + `SIGKILL` recovery PASS) → `.docs/quality/CHANGELOG.md` (`#76` 2026-12-14)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`