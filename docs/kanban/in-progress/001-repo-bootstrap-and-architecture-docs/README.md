# Card 001 — Repository Bootstrap, Architecture Docs & Walking Skeleton

- **Status:** `in-progress` (PR open `develop` -> `main` for stakeholder review)
- **Owner:** Bootstrap / Architecture

## Goal

Bootstrap the `TannerBrunscheon/Musically` repository from the initial technical specification with:
1. Proper branching (`develop` default, empty `main`, PR `develop` -> `main`, GitHub Rulesets).
2. Adapted `AGENTS.md`, `.agents/` skills/subagents/hooks, `.github/` CI & Dependabot from `TeeTimeTally`.
3. Ready-to-wire Railway Infrastructure as Code (`.railway/railway.ts` + GitHub Actions `railwayapp/config@v1`), Dockerfiles, and `docker-compose.yaml`.
4. Full requirements, architecture, SignalR contract, implementation roadmap, Kanban board, and Railway/GitHub walkthrough docs for review.
5. Basic compiling walking-skeleton projects (`Musically.API` `/health` + `/api/health`, `Musically.Tests`, `Musically.Database` `V1__bootstrap.sql`, `Musically.Web` landing probe).

## Acceptance Criteria

- [x] `main` branch initialized with empty root commit (0 files on `origin/main`).
- [x] `develop` branch created and set as GitHub default branch.
- [x] `.agents/`, `AGENTS.md`, `.editorconfig`, `.gitignore`, and `.github/` workflows configured.
- [x] `build/` Dockerfiles, `Caddyfile`, `docker-compose.yaml`, and `.railway/railway.ts` + GitOps CI created.
- [x] Minimal `.NET 10` API + xUnit tests, `Flyway` bootstrap SQL, and `Vue 3` health probe compile and pass lint/test gates.
- [x] `docs/requirements.md`, `docs/architecture.md`, `docs/signalr-contract.md`, `docs/implementation-plan.md`, and `docs/deployment/*` written for review (including **self-hosted Logto OIDC BFF (`HttpOnly` cookie) + guest-first player profile** design).
- [x] PR opened from `develop` -> `main` and GitHub Rulesets configured.
- [ ] User reviews remaining open decisions in `docs/requirements.md` and schema refinements in `docs/architecture.md`, then promotes PR -> `main` (moving this card to `done/`).
