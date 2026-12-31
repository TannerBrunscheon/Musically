# Documentation Floor Map — Musically (LFE)

> **LLM instruction:** Read this immediately after `.agents/pipeline_status.md`. Every file in `docs/` is indexed below.

## Core Philosophy
> *"Thinking in the Human. Processing in the AI. Truth in the Documentation."*

- **`docs/` (The Library):** Permanent, verified project & protocol knowledge.
- **`.agents/plans/` (Coordination Layer):** Ephemeral per-mission planning/inspection artifacts cleared by `/lfe-archivist`.

## Navigation Map

| Layer | File | Purpose |
| :--- | :--- | :--- |
| Entrance Card | [`.agents/pipeline_status.md`](../.agents/pipeline_status.md) | Live session state, coordination checkboxes, session count |
| Agent Guide | [`.agents/GUIDE.md`](../.agents/GUIDE.md) | Canonical LFE workflow & Musically bindings |
| User Manual | [`user-manual.md`](./user-manual.md) | Human guide for driving LFE sessions |
| Domain Glossary | [`glossary.md`](./glossary.md) | Canonical domain entities & terminology |
| Root Overview | [`README.md`](../README.md) | Quickstart & repository structure |
| External Work Board | [GitHub Issue Board](https://github.com/TannerBrunscheon/Musically/issues) | Native repo `PlanningStatus` + `status:*` labels synced via `.agents/scripts/gh_project.py` |
| Agent Tooling | [`.agents/skills/`](../.agents/skills/) · [`.agents/agents/`](../.agents/agents/) | 24 skills (`lfe-*` + `lfe-github-project`) & read-only reviewers |

## Shelves in `docs/`

- **Protocol (`protocol/`):** [Shelf Index](./protocol/README.md) · [`ASSEMBLY_LINE.md`](./protocol/ASSEMBLY_LINE.md) · [`COORDINATION_FILES.md`](./protocol/COORDINATION_FILES.md) · [`GOVERNANCE.md`](./protocol/GOVERNANCE.md) · [`INDUSTRY_STANDARDS.md`](./protocol/INDUSTRY_STANDARDS.md) · [`LOOP_ARCHITECTURE.md`](./protocol/LOOP_ARCHITECTURE.md) · [`PERSONAS.md`](./protocol/PERSONAS.md) · [`SHELF_INDEX_TEMPLATE.md`](./protocol/SHELF_INDEX_TEMPLATE.md) · [`personas/`](./protocol/personas/README.md)
- **Domain (`domain/`):** [Shelf Index](./domain/README.md) · [`domain-knowledge.md`](./domain/domain-knowledge.md) · [`room-lifecycle.md`](./domain/room-lifecycle.md) · [`signalr-hub.md`](./domain/signalr-hub.md) · [`http-endpoints.md`](./domain/http-endpoints.md) · [`glossary.md`](./domain/glossary.md) · [`CONTEXT-MAP.md`](./domain/CONTEXT-MAP.md)
- **Architecture (`architecture/`):** [Shelf Index](./architecture/README.md) · [`engineering-standards.md`](./architecture/engineering-standards.md) · [`engine-layers.md`](./architecture/engine-layers.md) · [`runtime-topology.md`](./architecture/runtime-topology.md) · [`security-and-auth.md`](./architecture/security-and-auth.md) · [`simulation-harness.md`](./architecture/simulation-harness.md) · [`architecture-decisions.md`](./architecture/architecture-decisions.md)
- **Operations (`ops/`):** [Shelf Index](./ops/README.md) · [`railway-setup.md`](./ops/railway-setup.md) · [`branch-protection-and-ci.md`](./ops/branch-protection-and-ci.md) · [`local-testing-and-smoke.md`](./ops/local-testing-and-smoke.md)
- **Strategy (`strategy/`):** [`roadmap.md`](./strategy/roadmap.md)
- **Quality (`quality/`):** [Shelf Index](./quality/README.md) · [`CHANGELOG.md`](./quality/CHANGELOG.md) · [`known-issues.md`](./quality/known-issues.md) · [`PROTOCOL_DEBT.md`](./quality/PROTOCOL_DEBT.md) · [`validation-baselines.md`](./quality/validation-baselines.md) · [`inspector-config.md`](./quality/inspector-config.md) · [`RETENTION_RUNBOOK.md`](./quality/RETENTION_RUNBOOK.md)
- **Archive (`archive/`):** [Shelf Index](./archive/README.md) · [`architecture-decisions-history.md`](./archive/architecture-decisions-history.md) · [`changelog-history.md`](./archive/changelog-history.md) · [`known-issues-history.md`](./archive/known-issues-history.md) · [`protocol-debt-history.md`](./archive/protocol-debt-history.md)
