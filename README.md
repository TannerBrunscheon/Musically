# Musically

Monorepo for **Musically** — a real-time, multiplayer, host-led musical Wheel-of-Fortune trivia game built on `.NET 10`, `ASP.NET Core SignalR`, `PostgreSignalR`, `PostgreSQL 17`, `Flyway 13`, and `Vue 3`, hosted on Railway.

> **Current Status:** Bootstrap & Documentation Phase ([Card 001](docs/kanban/in-progress/001-repo-bootstrap-and-architecture-docs/README.md)). Requirements, proposed architecture, SignalR contracts, implementation cards, and a minimal walking-skeleton (`/health`, `/api/health`, `V1__bootstrap.sql`, Vue landing page) are ready on `develop` for review before Milestone 1 begins.

## Repository Layout

- `Musically.API/` — `.NET 10 LTS` Web API & SignalR Hub (`Health` probe scaffolded; `GameHub` & room engine planned in Cards `002`–`003`)
- `Musically.Tests/` — `xUnit` test project for pure domain logic & invariants
- `Musically.Web/` — `Vue 3 + TypeScript + Vite + Pinia + Bootstrap 5` SPA (served via `Caddy 2`)
- `Musically.Database/` — `PostgreSQL 17` Flyway migrations (`migrations/`) and local-only seeds (`seeds/`)
- `build/` — Dockerfiles (`API`, `Web` + `Caddyfile`, `Flyway`) and `docker-compose.yaml` (Railway infra is defined in [`.railway/railway.ts`](.railway/railway.ts) and applied via GitHub Actions)
- `docs/` — [Documentation Hub](docs/README.md), [Requirements](docs/requirements.md), [Architecture](docs/architecture.md), [SignalR Contract](docs/signalr-contract.md), [Implementation Plan](docs/implementation-plan.md), [Deployment Guides](docs/deployment/railway-setup.md), and [Kanban Board](docs/kanban/README.md)

## Branching Workflow

* **`develop`** (default branch) — integration branch deployed to Railway `test`.
* **`main`** — production release branch deployed to Railway `production` (currently empty via root commit while Card `001` is under PR review).

## Quick Start (Local Development)

```bash
# Full stack (Postgres 17 + Flyway + API on :5200 + Caddy Web on :8080)
docker compose -f build/docker-compose.yaml up --build
```

Or run services individually for fast hot-reload:

```bash
# Backend API (.NET 10)
dotnet watch --project Musically.API

# Backend Tests
dotnet test Musically.sln

# Frontend Web (Vue 3 + Vite)
cd Musically.Web
npm ci
npm run dev
```
