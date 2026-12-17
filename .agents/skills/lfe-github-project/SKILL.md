---
name: lfe-github-project
description: Synchronize Musically's LFE missions, slices, and follow-up debt with GitHub Issues and the repository Issue Board (Todo, In progress, In review, Done), and perform idempotent Mission Setup (issue status + linked work branch).
---

# LFE GitHub Issue Board Integration

Bridge LFE's local `.plans/` pipeline with **`TannerBrunscheon/Musically`'s built-in GitHub Issue Board** (`PlanningStatus` + `status:*` labels) using `.agents/scripts/gh_project.py`.

## Mission Setup (branch + issue wiring)

Idempotent, crash-safe preparation for a slice **before the Architect plans it**. Dispatched by `/lfe-boot` (Step 6) once an issue `#<num>` is selected, or run by `/lfe-architect` (Step 1) on resume when `.plans/branch_prep.md` is missing. Re-runnable from any partial state: each step checks its own marker before mutating.

**Inputs:** `#<num>` (required) · `<type>` ∈ {`feat`, `fix`, `core`, `refactor`, `chore`} (required) · slice number `N` when `03_slices.md` defines multiple slices (else omit).

1. **Move the issue to In progress** (idempotent — safe if already there):
   `python3 .agents/scripts/gh_project.py move <num> --status in-progress`
2. **Refresh the base:** `git fetch origin develop`.
3. **Create a GitHub-linked work branch** so it appears under the issue's *Development* section:
   - Name per `LLM_AGENT_GUIDE.md` §10: `<type>/<num>[-s<N>]-<short-kebab-slug>` (single-PR issues omit `-s<N>`; multi-slice issues include it).
   - **Clean cut from `develop`:** `gh issue develop <num> --base develop --name <type>/<num>-<slug> --checkout`.
   - **Multi-slice, stacking on an unmerged prior slice:** cut from that slice's branch/commit instead —
     `git checkout -b <type>/<num>-s<N>-<slug> <prior-slice-branch-or-sha>` then
     `gh issue develop <num> --name <type>/<num>-s<N>-<slug>` (links the existing branch; no `--checkout`).
4. **Verify the linkage:** `gh issue develop --list <num>` shows the branch. A local branch that exists but is unlinked must be deleted and re-created via `gh issue develop`.
5. **Refresh the slice tracker** (multi-slice issues): `python3 .agents/scripts/gh_project.py sync-slices --parent <num>`; keep the `<!-- lfe-slice-tracker -->` checklist current.
6. **Record the result** to `.plans/branch_prep.md` (frontmatter + typed fields per `COORDINATION_FILES.md`) so `/lfe-architect` and `/lfe-builder` confirm branch + issue status from disk, not conversation. Re-running overwrites in place — safe to resume after a crash.

**Conflict & safety:** never branch off `develop`, `main`, or an older merged branch; never force-push; never mutate Railway `production`. If `#<num>` already has an open linked branch for this slice whose head differs from the recorded SHA, stop and surface the conflict to the Brain rather than silently reusing it.

## Commands (`python3 .agents/scripts/gh_project.py`)

| Task | Command |
| :--- | :--- |
| View open Issue Board | `python3 .agents/scripts/gh_project.py board` |
| Filter active & todo work | `python3 .agents/scripts/gh_project.py board --status todo --status in-progress` |
| Inspect an issue + board status | `python3 .agents/scripts/gh_project.py view <num>` |
| Move card to `In progress` | `python3 .agents/scripts/gh_project.py move <num> --status in-progress` |
| Create issue straight to `Todo` | `python3 .agents/scripts/gh_project.py create --title "..." --body-file <file> --area api,web --status todo` |
| Sync LFE slices comment to parent issue | `python3 .agents/scripts/gh_project.py sync-slices --parent <num>` |
| Prepare `develop` → `main` release rollup | `python3 .agents/scripts/gh_project.py release-rollup` |

## Pipeline Binding Points

1. **Orientation / Start Work (`/lfe-boot` Step 6, `/lfe-architect` Step 1, `/lfe-scout`):** run **Mission Setup** (above) for the target `#<num>` — issue → `In progress` + linked branch + `branch_prep.md`. The Architect reads `branch_prep.md` instead of re-doing branch prep.
2. **Slices Approved (`/lfe-to-issues`):** ensure a repository issue exists (create one with `create` if starting from scratch) and record `issue: <num>` cleanly in `.plans/03_slices.md` / `.plans/active_plan.md`. Run `sync-slices --parent <num>` to keep the GitHub issue aligned.
3. **Implementation (`/lfe-builder`):** verify the active branch matches `branch_prep.md` and `#<num>` remains **`In progress`**.
4. **End of Pipeline Deliverable (`/lfe-archivist` / `/lfe-scout`):** commit all verified code, docs, and cleaned `.plans/`, push the branch, and **open a PR targeting `develop`** containing `Refs #<num>` (never `Closes` on `develop`). Leave `#<num>` in **`In progress`** while the PR is open.
5. **Automatic `In progress` → `In review` (`.github/workflows/issue-lifecycle.yml`):** when the PR merges into `develop`, GitHub Actions labels included issues `status:in-test` and moves native status to **`In review`**.
6. **Production Release Rollup (`develop` → `main` with Changelog) → `Done`:** run `python3 .agents/scripts/gh_project.py release-rollup`, add the release entry to `.docs/quality/CHANGELOG.md`, and open a release PR targeting `main` listing `Closes #<num>`. Merging into `main` closes every included issue → **`Done`**.
7. **Deferrals:** never create standalone deferral issues — non-blocking findings go to .plans/deferrals.md and are resolved by the trailing Deferral Sweep slice; a separate issue only for a structural item the Brain approves.