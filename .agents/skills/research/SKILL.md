---
name: research
description: >-
  Investigate a focused technical question for Musically (.NET 10, ASP.NET Core SignalR,
  PostgreSignalR, Npgsql, PostgreSQL 17, Vue 3, Flyway, Railway, Caddy, Cloudflare R2)
  from primary documentation and source code.
---

# Research

Find out what is actually documented or implemented, with verified citations, and explain what it means for Musically.

## Workflow

1. **Frame the question:** Restate the technical question clearly and identify the relevant local files (`Program.cs`, `GameHub.cs`, `Caddyfile`, `V1__bootstrap.sql`, `docs/architecture.md`, etc.).
2. **Gather primary sources:** Use the `research` subagent (or `define_subagent` with [researcher.md](../../agents/researcher.md)) and `search_web` targeting official docs (`learn.microsoft.com`, `npgsql.org`, `nuget.org`, `vuejs.org`, `caddyserver.com`, `docs.railway.com`, `postgresql.org/docs`, `developers.cloudflare.com/r2`).
3. **Separate facts from inference:** Never invent URLs or APIs. Mark anything not directly opened as *unverified*.
4. **Report:** Short answer, verified findings with links/reading depth, risks or disconfirming evidence, and concrete recommendation for Musically.
