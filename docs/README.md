# Musically Documentation Hub

Welcome to the **Musically** documentation suite. Active tasks, feature proposals, and status tracking live in **[GitHub Issues](https://github.com/TannerBrunscheon/Musically/issues)**.

## Suggested Review Order

1. **[Requirements Specification](requirements.md)** — Functional & non-functional requirements derived from the initial game specification, plus **6 open decisions** for your sign-off.
2. **[Proposed Technical Architecture](architecture.md)** — System topology, hot-path concurrency model (`RoomRuntimeState` + `SemaphoreSlim`), `PostgreSignalR` (`ChannelRouting.Shared`), round state machine, async persistence pipeline, and **2 schema refinements** proposed over the initial draft spec.
3. **[SignalR & HTTP Contract](signalr-contract.md)** — Strongly-typed `IGameClient` and `GameHub` signatures, DTO definitions, group topology (`< 1 KB` budget), WebSocket transport pinning, and reconnection recovery protocol.
4. **[Phased Implementation Plan](implementation-plan.md)** — Roadmap mapping Milestones 1–4 (+ media & hardening) to tracked GitHub Issues (`#22`–`#28`) with verification gates and risk mitigations.
5. **[GitHub Issues Backlog](https://github.com/TannerBrunscheon/Musically/issues)** — Feature proposals (`status:todo`), active branches (`status:in-progress`), and `test`-deployed items (`status:in-test`).
6. **Deployment & Governance Guides:**
   * **[Railway Setup Walkthrough](deployment/railway-setup.md)** — Step-by-step instructions to provision Railway (`test` & `production`), Postgres, and the 3 services (`API`, `Web`, `Flyway`).
   * **[GitHub Branch Protection Walkthrough](deployment/github-branch-protection.md)** — How `develop` and `main` rulesets are configured and how to customize checks in the GitHub UI.
