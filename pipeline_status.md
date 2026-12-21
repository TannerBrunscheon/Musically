# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IDLE] |
| **Active Persona** | None |
| **Active Mission** | None (`#150` PR opened on `chore/150-playwright-e2e` stacked on `feat/67-s4-standings-and-regulars`) |
| **Pipeline Phase** | Idle (ready for next mission) |
| **Coordination Files** | 01 ⬜  02 ⬜  03 ⬜  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 34 |
| **Last Architecture Sweep** | 30 (2026-12-21) |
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
- `#67` — Weekly Leagues, Multi-Host Management, Team Rosters & Regular Badges (Slices 1–4 shipped as stacked PRs `#147` → `#148` → `#149` → `#151`: `V14` schema, `LeagueSettingsNormalizer`, SHA-256 invites, persistent teams & Captain hand-off, `MatchEventSettingsDto` binding, idempotent `league_match_results`, Stage dead-center title & solved Theme banner, `RegularBadgeEvaluator`, live Standings, `/profile` wins & `AvgPointsPerGuessedSong` + auto guest claim; `427/427` xUnit, `101/101` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#67` 2026-12-21)
- `#69` — Guess the Theme Bonus Round & Playlist Privacy (`V13` round theme columns, `ThemeRulesDto`, privacy scrubbing on non-host snapshots/summaries, event-sourced FIFO guesses, multi-winner + Team dedup + `Relative` on-top bonus, `EndOfRound` Undo, started-round lock, gear dropdown consolidating Playlist/Songs/Shuffle/Theme/Remove, `X` dismiss triage, `Add Rule` fix; `414/414` xUnit, `98/98` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#69` 2026-12-21)
- `#56` — Teams Mode, Match Settings, Raffles Wiring & Nested Leaderboards (numeric `CompetitionFormat`, atomic `CreateGameRoom` `matchSettings`, `RoomGrain.Timers.cs` + `RoomEventSerializer` descriptor map, `#55` team-raffle seam, Host `Hide offline` toggle, Stage entity pagination & auto-scroll podium, `RenameTeam`, team-rank fix; `409/409` xUnit, `94/94` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#56` 2026-12-21)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`