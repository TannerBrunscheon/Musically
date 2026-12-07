# GitHub Branching, CI & Project Board Lifecycle

## Branch Topology & Rulesets
```text
feat/<slug> ──(PR: Refs #<issue>)──▶ develop (Railway test) ──(PR: Closes #<issue>)──▶ main (Railway prod)
```
- **`develop` (`~DEFAULT_BRANCH`):** Integration branch deployed to Railway `test`. Blocks branch deletion and force-pushes.
- **`main`:** Production branch deployed to Railway `production`. Requires Pull Requests (0 external approvals for solo flow) and blocks deletion/force-pushes (`https://github.com/TannerBrunscheon/Musically/settings/rules`).

## Automated Issue & GitHub Project #1 Sync
[`.github/workflows/issue-lifecycle.yml`](../../.github/workflows/issue-lifecycle.yml) + [`.agents/scripts/gh_project.py`](../../.agents/scripts/gh_project.py) keep GitHub Issues and **Project #1 (`Musically`)** aligned:
- **PR open targeting `develop` (`Refs #<issue>`):** Moves issue to label `status:in-progress` + Project #1 column **`In Progress`**.
- **PR merged to `develop`:** Keeps issue **open** (`Refs`, never `Closes` on `develop`), moves label to `status:in-test` + Project #1 column **`In Test`**.
- **PR merged to `main` (`Closes #<issue>`):** Closes issue, removes `status:*` labels, and moves Project #1 column to **`Done`**.

## Required CI Checks ([`.github/workflows/build.yml`](../../.github/workflows/build.yml))
- `validate-config` (`hooks.json`, `pre-tool-guard.py`, `railway.ts` typecheck)
- `dotnet` (`.NET 11` Release build + Postgres 17 `dotnet test Musically.sln`)
- `web` (`oxlint`, `vue-tsc --build`, `vite build`, `vitest run`)
- `compose-smoke` (builds & boots local Compose stack + runs `scripts/smoke-test.mjs`)
