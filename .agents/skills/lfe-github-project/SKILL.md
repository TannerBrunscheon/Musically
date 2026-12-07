---
name: lfe-github-project
description: Synchronize Musically's LFE missions, slices, and follow-up debt with GitHub Issues and the repository Issue Board (Todo, In progress, In review, Done).
---

# LFE GitHub Issue Board Integration

Bridge LFE's local `.plans/` pipeline with **`TannerBrunscheon/Musically`'s built-in GitHub Issue Board** (`PlanningStatus` + `status:*` labels) using `.agents/scripts/gh_project.py`.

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

1. **Orientation / Start Work (`/lfe-boot`, `/lfe-architect`, `/lfe-scout`):** Run `board --status todo --status in-progress` to pick or confirm the target GitHub Issue `#<num>`, inspect its ACs (`view <num>`), branch cleanly off `origin/develop` (`feat/<slug>` / `fix/<slug>`), and **immediately** run `move <num> --status in-progress`.
2. **Slices Approved (`/lfe-to-issues`):** Ensure a repository issue exists (create one with `create` if starting from scratch) and record `issue: <num>` cleanly in `.plans/03_slices.md` / `.plans/active_plan.md`. Run `sync-slices --parent <num>` to keep the GitHub issue aligned.
3. **Implementation (`/lfe-builder`):** Verify the active branch is branched cleanly off `origin/develop` and `#<num>` remains **`In progress`**.
4. **End of Pipeline Deliverable (`/lfe-archivist` / `/lfe-scout`):** Commit all verified code, docs, and cleaned `.plans/`, push the branch, and **open a PR targeting `develop`** containing `Refs #<num>` (never `Closes` on `develop`). Leave `#<num>` in **`In progress`** while the PR is open.
5. **Automatic `In progress` → `In review` (`.github/workflows/issue-lifecycle.yml`):** When the PR merges into `develop`, GitHub Actions automatically labels all included issues `status:in-test` and moves their native Issue Board status to **`In review`** (keeping them open in the `Active` tab).
6. **Production Release Rollup (`develop` → `main` with Changelog) → `Done`:** When rolling accumulated `In review` / `status:in-test` work from `develop` into `main`, run `python3 .agents/scripts/gh_project.py release-rollup`, add the release rollup entry to `.docs/quality/CHANGELOG.md`, and open a release PR targeting `main` listing `Closes #<num>` for all included issues. Merging into `main` closes every included issue and sets native status to **`Done`**.
7. **Archivist Follow-ups:** Create deferred follow-up items with `create --status todo` so nothing stays orphaned in prose.
