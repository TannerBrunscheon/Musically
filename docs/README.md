# Musically Documentation Hub

Welcome to the **Musically** documentation suite. This repository is currently in the **Bootstrap & Architecture Review** phase ([Card 001](kanban/in-progress/001-repo-bootstrap-and-architecture-docs/README.md)).

## Suggested Review Order

1. **[Requirements Specification](requirements.md)** — Functional & non-functional requirements derived from the initial game specification, plus **6 open decisions** for your sign-off.
2. **[Proposed Technical Architecture](architecture.md)** — System topology, hot-path concurrency model (`RoomRuntimeState` + `SemaphoreSlim`), `PostgreSignalR` (`ChannelRouting.Shared`), round state machine, async persistence pipeline, and **2 schema refinements** proposed over the initial draft spec.
3. **[SignalR & HTTP Contract](signalr-contract.md)** — Strongly-typed `IGameClient` and `GameHub` signatures, DTO definitions, group topology (`< 1 KB` budget), WebSocket transport pinning, and reconnection recovery protocol.
4. **[Phased Implementation Plan](implementation-plan.md)** — Roadmap mapping Milestones 1–4 (+ media & hardening) to Kanban cards `001`–`007` with verification gates and risk mitigations.
5. **[Kanban Board](kanban/README.md)** — Card index across `todo/`, `in-progress/`, and `done/`.
6. **Deployment & Governance Guides:**
   * **[Railway Setup Walkthrough](deployment/railway-setup.md)** — Step-by-step instructions to provision Railway (`test` & `production`), Postgres, and the 3 services (`API`, `Web`, `Flyway`).
   * **[GitHub Branch Protection Walkthrough](deployment/github-branch-protection.md)** — How `develop` and `main` rulesets are configured and how to customize checks in the GitHub UI.
