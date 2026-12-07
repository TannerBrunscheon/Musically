# GitHub Branching, CI & Issue Board Lifecycle

## Branch Topology & Rulesets
```text
feat/<slug> ──(PR: Refs #<issue>)──▶ develop (Railway test) ──(PR: Closes #<issue>)──▶ main (Railway prod)
```
- **`develop` (`~DEFAULT_BRANCH`):** Integration branch deployed to Railway `test`. Blocks branch deletion and force-pushes.
- **`main`:** Production branch deployed to Railway `production`. Requires Pull Requests (0 external approvals for solo flow) and blocks deletion/force-pushes (`https://github.com/TannerBrunscheon/Musically/settings/rules`).

## Automated Issue Board Lifecycle
[`.github/workflows/issue-lifecycle.yml`](../../.github/workflows/issue-lifecycle.yml) + [`.agents/scripts/gh_project.py`](../../.agents/scripts/gh_project.py) enforce the 4-stage lifecycle on GitHub's native repository Issue Board (`PlanningStatus` + `status:*` labels) across PR title/body and commit references (`#N`):
- **Issue Work Starts (Boot / Architect / Scout / Builder):** Branch cleanly off `origin/develop` and run `gh_project.py move <num> --status in-progress` (native **`In progress`** / `status:in-progress`).
- **Pipeline Output (`/lfe-archivist` / `/lfe-scout`):** Commit, push, and open a PR targeting `develop` (`Refs #<issue>`). Opening keeps `#<issue>` in **`In progress`** / `status:in-progress`.
- **PR Merged to `develop`:** Keeps `#<issue>` **open**, sets label `status:in-test` + native **`In review`** (`develop` -> Railway `test`).
- **Release Rollup PR Merged to `main`:** Run `gh_project.py release-rollup`, prepend a release entry in `.docs/quality/CHANGELOG.md`, and open a `develop -> main` PR (`Closes #<issue>` across included `In review` issues/commits). Merging closes all included issues, strips `status:*` labels, and moves native status -> **`Done`**.

## Required CI Checks ([`.github/workflows/build.yml`](../../.github/workflows/build.yml))
- `validate-config` (`hooks.json`, `pre-tool-guard.py`, `railway.ts` typecheck)
- `dotnet` (`.NET 11` Release build + Postgres 17 `dotnet test Musically.sln`)
- `web` (`oxlint`, `vue-tsc --build`, `vite build`, `vitest run`)
- `compose-smoke` (builds & boots local Compose stack + runs `scripts/smoke-test.mjs`)
