---
name: status
description: >-
  Report where Musically stands — current git branch and open PRs, local Docker Compose
  containers, Railway test environment deployment status, and Kanban cards — read-only.
---

# Project Status

Give a concise, accurate status snapshot of Musically without modifying any files.

## Workflow

1. **Git & PRs:** Run `git status -s`, `git branch -a`, and `gh pr list --repo TannerBrunscheon/Musically --state open`.
2. **Local Docker Stack:** Run `docker compose -f build/docker-compose.yaml ps -a` (if Docker is running).
3. **Railway `test` (strictly read-only, `--environment test` only):** Check `railway deployment list --service API --environment test --limit 2`, `Web`, and `Flyway` (if linked).
4. **Kanban & Docs:** Inspect `docs/kanban/{todo,in-progress,done}/` and summarize what is proposed, in progress on `develop`, and done on `main`.
5. **Report** concisely in under 25 lines with recommended next action.
