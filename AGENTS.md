# AGENTS.md — Compatibility Pointer

> **LFE Repository:** Canonical AI-agent rules live in [`.agents/GUIDE.md`](.agents/GUIDE.md) and live session state lives in [`.agents/pipeline_status.md`](.agents/pipeline_status.md). Run `/lfe-boot` at session start before making edits.

## Quick Verification & Dev Commands

| Task | Command |
| :--- | :--- |
| Backend build | `dotnet build Musically.sln` |
| Backend tests (needs local `db`) | `dotnet test Musically.sln` |
| Frontend lint | `npm --prefix Musically.Web run lint:oxlint` |
| Frontend typecheck + build | `npm --prefix Musically.Web run build` |
| Frontend unit tests | `npm --prefix Musically.Web test -- --run` |
| Browser E2E tests (local stack w/ `ENABLE_DEV_LOGIN=true`) | `npm --prefix Musically.Web run test:e2e` |
| GitHub Issue Board | `python3 .agents/scripts/gh_project.py board` |
| Local DB + Flyway seed | `docker compose -f infra/docker/docker-compose.yaml up -d db flyway` |
| Full local stack | `docker compose -f infra/docker/docker-compose.yaml up --build` |

## Sub-Project Rules & Documentation Hub
- **Library Floor Map:** [docs/README.md](docs/README.md) · **Canonical Glossary:** [docs/glossary.md](docs/glossary.md)
- **Backend `.NET 11` rules:** [Musically.API/AGENTS.md](Musically.API/AGENTS.md)
- **Frontend `Vue 3` rules:** [Musically.Web/AGENTS.md](Musically.Web/AGENTS.md)
- **Database migrations:** [Musically.Database/README.md](Musically.Database/README.md)
