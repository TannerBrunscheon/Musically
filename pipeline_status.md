# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] |
| **Active Persona** | Inspector |
| **Active Mission** | `#121` — Game-Wide Rules Configuration, Presets, 'Game Rules' Tab & Player Pass |
| **Pipeline Phase** | Phase 3 — Inspector (Slice 1: `PASSED` technical → awaiting human visual sign-off) |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ✅  plan_critique ✅  build ✅  tdd ✅  critique ✅  inspect ⬜ |
| **Session Count** | 26 |
| **Last Architecture Sweep** | 25 (2026-12-17) |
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
- **Hygiene Sweep 25** — Architecture deepening (`GameGroupNames` → `RoomDomainRules`, gateway slimming, join-binding verification, Postgres auth/read-model split), doc-warning cleanup & branch-linkage removal (`353/353` xUnit, `21/21` DAG+serializer, `69/69` Vitest; backend-only `VISUAL-OK` N/A) → `.docs/quality/CHANGELOG.md` (Hygiene Sweep 25 2026-12-17)
- `#123` — Event & Snapshot Schema Versioning, Replay Compatibility & Legacy Adapter Cleanup (Slices 1–5 complete; final Deferral Sweep resolved Slice-2/3 ledger items, single-authority hydration/roster residuals, `hasSolvedCurrentSong` parity, Hub default `totalRounds = 3`, on-demand legacy-naming audit; `352/352` xUnit, `21/21` DAG+serializer, `69/69` Vitest, Visual Sign-off `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#123` 2026-12-17)
- `#43` — Stuck & Abandoned Room Cleanup, Host End/Abandon, TTL Eviction & Layer 3 Mutation Guard (Slices 1–4 complete; Layer `1`/`2` `RecordAndApplyEvent` IL guard, uniform `* -> Finished`, `5m` Buffering skip / `1h` Paused & Summary / `3h` Lobby, proactive `/host` banner + `CloseOpenHostRoom` / `ReplaceAndCreateGameRoom`, `65m`/`3h` recovery; `352/352` xUnit, `69/69` Vitest, Visual Sign-off `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#43` 2026-12-14)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`