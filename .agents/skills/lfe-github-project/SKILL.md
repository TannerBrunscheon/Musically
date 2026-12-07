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

## Pipeline Binding Points

1. **Orientation (`/lfe-boot` / `/lfe-whats-next`):** Run `board --status todo --status in-progress` to pick or confirm the target GitHub Issue for the mission, then inspect its ACs with `view <num>`.
2. **Slices Approved (`/lfe-to-issues`):** Ensure an issue exists on Project #1 (create one with `create` if starting from scratch) and record `issue: <num>` cleanly in `.plans/03_slices.md` / `.plans/active_plan.md`. Run `sync-slices --parent <num>` to keep the GitHub issue aligned.
3. **Implementation Start (`/lfe-builder`):** Run `move <num> --status in-progress` when starting work on the branch.
4. **PR Rules (`.github/workflows/issue-lifecycle.yml`):**
   - PRs targeting `develop` include `Refs #<num>` (never `Closes` — CI automatically moves Project #1 to `In Test` + `status:in-test` on merge).
   - Release PRs targeting `main` include `Closes #<num>` (CI closes shipped issues and moves Project #1 to `Done`).
5. **Archivist Follow-ups (`/lfe-archivist`):** Create deferred follow-up items with `create --status todo` so nothing stays orphaned in prose.
