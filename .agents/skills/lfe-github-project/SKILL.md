---
name: lfe-github-project
description: Synchronize Musically's LFE missions, slices, and follow-up debt with GitHub Issues and GitHub Project #1 (Todo, In Progress, In Test, Done).
---

# LFE GitHub Project Integration (`Project #1`)

Bridge LFE's local `.plans/` pipeline with **`TannerBrunscheon`'s GitHub Project V2 #1 ("Musically")** using `.agents/scripts/gh_project.py`.

## Commands (`python3 .agents/scripts/gh_project.py`)

| Task | Command |
| :--- | :--- |
| View Project #1 backlog | `python3 .agents/scripts/gh_project.py board` |
| Filter active & todo work | `python3 .agents/scripts/gh_project.py board --status todo --status in-progress` |
| Inspect an issue + board column | `python3 .agents/scripts/gh_project.py view <num>` |
| Move card to `In Progress` | `python3 .agents/scripts/gh_project.py move <num> --status in-progress` |
| Create issue straight to `Todo` | `python3 .agents/scripts/gh_project.py create --title "..." --body-file <file> --area api,web --status todo` |
| Sync LFE slices comment to parent issue | `python3 .agents/scripts/gh_project.py sync-slices --parent <num>` |
| Prepare `develop` → `main` release rollup | `python3 .agents/scripts/gh_project.py release-rollup` |

## Pipeline Binding Points

1. **Orientation / Start Work (`/lfe-boot`, `/lfe-architect`, `/lfe-scout`):** Run `board --status todo --status in-progress` to pick or confirm the target GitHub Issue `#<num>`, inspect its ACs (`view <num>`), branch cleanly off `origin/develop` (`feat/<slug>` / `fix/<slug>`), and **immediately** run `move <num> --status in-progress`.
2. **Slices Approved (`/lfe-to-issues`):** Ensure an issue exists on Project #1 (create one with `create` if starting from scratch) and record `issue: <num>` cleanly in `.plans/03_slices.md` / `.plans/active_plan.md`. Run `sync-slices --parent <num>` to keep the GitHub issue aligned.
3. **Implementation (`/lfe-builder`):** Verify the active branch is branched cleanly off `origin/develop` and `#<num>` remains **`In Progress`**.
4. **End of Pipeline Deliverable (`/lfe-archivist` / `/lfe-scout`):** Commit all verified code, docs, and cleaned `.plans/`, push the branch, and **open a PR targeting `develop`** containing `Refs #<num>` (never `Closes` on `develop`). Leave `#<num>` in **`In Progress`** while the PR is open.
5. **Automatic `In Progress` → `In Test` (`.github/workflows/issue-lifecycle.yml`):** When the PR merges into `develop`, GitHub Actions automatically labels all included issues `status:in-test` and moves Project #1 to **`In Test`** (leaving them open).
6. **Production Release Rollup (`develop` → `main` with Changelog) → `Done`:** When rolling accumulated `In Test` work from `develop` into `main`, run `python3 .agents/scripts/gh_project.py release-rollup`, add the release rollup entry to `.docs/quality/CHANGELOG.md`, and open a release PR targeting `main` listing `Closes #<num>` for all included issues. Merging into `main` closes every included issue and sets Project #1 to **`Done`**.
7. **Archivist Follow-ups:** Create deferred follow-up items with `create --status todo` so nothing stays orphaned in prose.
