# Inspector Sub-Skill Configuration — Musically

> **Owner**: Architect configures at project start; Brain may override per-mission via `## Inspector Overrides` in `.plans/active_plan.md`.
> **Read by**: `/lfe-inspector` during Sub-Skill Dispatch (before writing `critique.md`).

## Sub-Skill Registry

| Sub-skill | Enabled | Musically Focus |
|---|---|---|
| `lfe-security-check` | true | `[Authorize]` on Host Hub methods only (guests open), CSWSH WebSocket `Origin`, CSRF on mutating `/api/*`, `returnUrl` open-redirect guard, never broadcast `playerSessionId` or `playbackUri` to Players |
| `lfe-perf-check` | true | Zero synchronous DB I/O inside Hub methods / `RoomTickHostedService`, `SemaphoreSlim(1,1)` try/finally discipline, `< 1 KB` deltas / `< 4 KB` Top-15 broadcasts, single shared `NpgsqlDataSource`, `numReplicas = 1` |
| `lfe-complexity-check` | false | Enable via `## Inspector Overrides` for major engine, composable, or multi-step state changes |
| `lfe-dep-audit` | true | `Directory.Packages.props` central NuGet versions (never `.csproj` `Version=`), `Musically.Web/package.json` audit |
| `lfe-mutation-verify` | false | Enable via `## Inspector Overrides` for scoring, matching, sanitizer, or migration logic |
| `lfe-visual-check` | false | **Auto-armed by the Visual Floor** whenever touching `.vue`, `.css`, `Musically.Web/src/views/`, or `Musically.Web/src/components/` |

## Dispatch Order
1. `lfe-security-check` -> 2. `lfe-perf-check` -> 3. `lfe-complexity-check` -> 4. `lfe-dep-audit` -> 5. `lfe-mutation-verify` -> 6. `lfe-visual-check`.
Outputs go to `.plans/checks/<sub-skill-name>_findings.md` and aggregate into `.plans/critique.md`.

## Floor Rules (Cannot Be Disabled Below Floor)
- **Security Floor:** Always triggers on changes to `pipeline_status.md`, `LLM_AGENT_GUIDE.md`, `USER_MANUAL.md`, `README.md`, adapters (`CLAUDE.md`, `.antigravityrules`, etc.), `.github/workflows/**`, `Musically.API/Controllers/**`, `Musically.API/Hubs/**`, `build/Dockerfiles/Caddyfile`, or `.agents/scripts/**`.
- **Visual Floor:** Always arms `lfe-visual-check` (and requires `visual_confirmed` + `visual_signoff` in `inspection_report.md`) on touches to `.css`, `.scss`, `.html`, `.vue`, `.jsx`, `.tsx`, image assets, or `components/` / `views/`.
