# LFE Mission Control (Entrance Card)

> Bounded by the **entrance-card retention rule** (`GOVERNANCE.md` § Retention Policy): current state only · <= 12,000 chars · <= 3 pointers under Recent Missions · full history lives in `.docs/quality/CHANGELOG.md`.

| Category | Status / Value |
| :--- | :--- |
| **Integrity Score** | 🟢 [Integrity: 100%] |
| **Mission State** | [IN-FLIGHT: architect] |
| **Active Persona** | Architect |
| **Active Mission** | #67 — Weekly Leagues, Multi-Host Management, Team Rosters & Regular Badges |
| **Pipeline Phase** | Phase 1 — Architect (Slice 2 PR open; ready for Slice 3 planning) |
| **Coordination Files** | 01 ✅  02 ✅  03 ✅  plan ⬜  plan_critique ⬜  build ⬜  tdd ⬜  critique ⬜  inspect ⬜ |
| **Session Count** | 32 |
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
- `#69` — Guess the Theme Bonus Round & Playlist Privacy (`V13` round theme columns, `ThemeRulesDto`, privacy scrubbing on non-host snapshots/summaries, event-sourced FIFO guesses, multi-winner + Team dedup + `Relative` on-top bonus, `EndOfRound` Undo, started-round lock, gear dropdown consolidating Playlist/Songs/Shuffle/Theme/Remove, `X` dismiss triage, `Add Rule` fix; `414/414` xUnit, `98/98` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#69` 2026-12-21)
- `#56` — Teams Mode, Match Settings, Raffles Wiring & Nested Leaderboards (numeric `CompetitionFormat`, atomic `CreateGameRoom` `matchSettings`, `RoomGrain.Timers.cs` + `RoomEventSerializer` descriptor map, `#55` team-raffle seam, Host `Hide offline` toggle, Stage entity pagination & auto-scroll podium, `RenameTeam`, team-rank fix; `409/409` xUnit, `94/94` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#56` 2026-12-21)
- `#55` — Drink Raffles: Ticket Rules, Live Stage Draw & Mobile Claim Flow (descriptor-driven `IRaffleTicketRule` + `RAFFLE_RULE_DESCRIPTORS`, `song_participation`/`song_winner`/`song_score_suffix`/`song_score_contains` with default `11` contains & `111` suffix, enabled on all presets except Hardcore Purist, event-sourced `RoomRaffleState`, 3.5s spoiler-safe spin & `AutoAdvance` pause, Host/Stage/Player UI; `400/400` xUnit, `89/89` Vitest, `VISUAL-OK`) → `.docs/quality/CHANGELOG.md` (`#55` 2026-12-21)

---

## � Navigation
- **Floor Map:** [.docs/README.md](.docs/README.md)
- **Domain Glossary:** [CONTEXT.md](CONTEXT.md)
- **User Manual:** [USER_MANUAL.md](USER_MANUAL.md)
- **Roadmap & Issues:** [.docs/strategy/roadmap.md](.docs/strategy/roadmap.md) · [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues)
- **What's Next:** Run `/lfe-whats-next`