# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [MISSION COMPLETE] |
| **Active Persona** | Archivist |
| **Active Mission** | `(none)` |
| **Pipeline Phase** | Idle — `#49` complete (`refactor/49-passive-stage-display`, PR targeting `develop`) |
| **Coordination Files** | 01 ⬜  02 ⬜  03 ⬜  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 27 |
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
- `#49` — Passive Receiver Stage Display & Server-Driven Reveal State (Slices 1–3 complete; `ScoreboardRevealStepAdvancedEvent`, `StageJoinQrOverlaySetEvent`, `NotifyStageRevealCompleted` + 60s hack removed, passive `ChunkedLeaderboardReveal.vue` + `StageJoinQrOverlay.vue`, Round 1 Stage-connected gate + live `DisplayConnectionCountUpdated`, Icebox `#135`; `385/385` xUnit, `81/81` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#49` 2026-12-20)
- `#48` — Dynamic Live Game Round Controls & Snapshot Lockout Parity (Slices 1–3 complete; `RoundPlanAddedEvent`/`RoundPlanRemovedEvent`, `QueueRoundPlanDecisions`, atomic Postgres `SyncRoundPlansAndTotalRoundsAsync`, `FinishGame` co-located in `GameFlowService`, `AddGameRound`/`RemoveGameRound` RPCs + Host Song Queue UI, `RoomSnapshot` `GuessAttempts`/`PassedSessionIds` parity; `385/385` xUnit, `78/78` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#48` 2026-12-20)
- `#121` — Game-Wide Rules Configuration, Presets, 'Game Rules' Tab & Give Up (Slices 1–5 complete; nested `RoomOptionsDto`, 4 presets + `Custom`, `<InfoTooltip>` standard, configurable scoring/reveals/matching/`RequireFeaturedArtist`, `PlayerPassedEvent` + Give Up, `EndSongEarlyMode` thresholds, `LockRoomAfterStart`, `HideLiveScoresUntilSummary`, replay parity; `380/380` xUnit, `76/76` Vitest, Visual Sign-off `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#121` 2026-12-20)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`