# Proposal — Mission Setup (Option A) — apply-ready bundle

> **Owner:** Architect (drafted) · **Applies to:** `.agents/skills/**` + `kilo.jsonc` — outside the Architect write lane, so the Brain applies these.
> **Already applied in-lane:** `.docs/protocol/COORDINATION_FILES.md` and `.docs/protocol/ASSEMBLY_LINE.md` register `branch_prep.md` and wire Mission Setup into Phase 0/1.

Apply the four blocks below, then restart/reload so the `kilo.jsonc` permission change takes effect.

---

## 1. `.agents/skills/lfe-github-project/SKILL.md` — replace entire file

```markdown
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
7. **Archivist Follow-ups:** create deferred items with `create --status todo` so nothing stays orphaned in prose.
```

---

## 2. `.agents/skills/lfe-boot/SKILL.md` — replace Step 6

Replace the whole `### Step 6 — …` block with:

```markdown
### Step 6 — Issue Assignment, Mission Setup & Complexity Gate
1. **Select the issue.** If no specific issue number was supplied, read the active backlog with `python3 .agents/scripts/gh_project.py board --status todo --status in-progress`. Once `#<num>` is chosen, proceed.
2. **Dispatch Mission Setup** (issue status + GitHub-linked work branch), owned by `/lfe-github-project`:
   - Run `/lfe-github-project` **Mission Setup** for `#<num>` (branch `<type>` + optional slice number). It moves `#<num>` → **`In Progress`**, creates the **GitHub-linked work branch** via `gh issue develop` (names per `LLM_AGENT_GUIDE.md` §10), refreshes the `<!-- lfe-slice-tracker -->` comment, and records the result to `.plans/branch_prep.md`.
   - Never work directly on `develop`, `main`, or an older merged branch. On a multi-slice issue whose prior slice's PR is unmerged, stack the new branch on that slice's branch (the skill handles base selection).
   - **Resume-safe:** if `.plans/branch_prep.md` already exists for this slice, skip re-running and continue.
3. Ask the user:
> *"Is this a **Major Architectural Change** (Full Pipeline) or a **Minor Fix** (Scout Mode)?"*
```

---

## 3. `.agents/skills/lfe-architect/SKILL.md` — replace Workflow step 1

Replace the line beginning `1. **Issue Status & Branch Prep**:` with:

```markdown
1. **Issue Status & Branch Prep**: When starting a mission linked to GitHub Issue `#<num>`, confirm `.plans/branch_prep.md` exists for the current slice. If it is missing, dispatch `/lfe-github-project` **Mission Setup** (issue → `In Progress`, GitHub-linked work branch via `gh issue develop`, `branch_prep.md` written) before drafting the plan; if it already exists, read it to confirm the branch and issue status from disk. Never branch off `develop`, `main`, or an older merged branch — a multi-slice issue's branch that stacks on an unmerged prior slice is expected.
```

---

## 4. `kilo.jsonc` — widen the `lfe-architect` bash lane

In `agent.lfe-architect.permission.bash`, add three entries so Mission Setup can run under the Architect:

```json
        "bash": {
          "*": "deny",
          "*git status*": "allow",
          "*git branch*": "allow",
          "*git log*": "allow",
          "*git diff*": "allow",
          "*git fetch*": "allow",
          "*git checkout*": "allow",
          "*gh_project.py*": "allow",
          "*gh issue comment*": "allow",
          "*gh issue view*": "allow",
          "*gh issue develop*": "allow",
          "*gh api*": "allow"
        }
```

> The `edit` lane is **unchanged**: protocol/skill authorship (`.agents/skills/**`) stays a Brain action, not a per-mission persona duty.

---

## After applying
Restart/reload Kilo so the `kilo.jsonc` lane change takes effect. Then confirm the Slice 2 **branch/base decision** (stack on `14bc1a5` vs. merge `#124` first) and I will run `/lfe-github-project` Mission Setup for `#123` Slice 2, write `.plans/branch_prep.md`, and proceed.
