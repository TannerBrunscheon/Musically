---
name: refactor
description: >-
  Carry out a behaviour-preserving refactor across Musically.API, Musically.Tests,
  and Musically.Web (renames, moving components, extracting shared helpers, updating
  SignalR DTOs/contracts) safely and in verified batches.
---

# Refactor

A refactor changes structure, not behaviour. Never mix a feature addition or bug fix into the same change.

## Workflow

1. **Scope it:** Search across `Musically.API`, `Musically.Tests`, `Musically.Web/src`, and `docs/` for all references: SignalR Hub methods (`GameHub`), `IGameClient` events, DTO property names (JSON camelCase in TS models vs. PascalCase in C#), Pinia stores, router names, and tests.
2. **Confirm behaviour preservation:** Verify SignalR contracts, JSON payloads, and UI behavior remain identical unless explicitly part of the refactor.
3. **Apply in batches:** Group related changes (e.g., API contract extraction first, then Web consumers).
4. **Verify after each batch:**
   * `dotnet test Musically.sln` (0 warnings, 0 errors)
   * `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build`
5. **Report:** Summarize what changed, file/site counts, and exact verification results.
