---
name: challenge
description: >-
  Red-team a Musically proposal, SQL migration, SignalR contract, concurrency design,
  scoring/matching change, or git diff using an independent critic subagent with a fresh
  context to uncover bugs, race conditions, and hidden assumptions. Read-only.
---

# Challenge

The critique comes from an independent `critic` subagent with a fresh context, defined using [critic.md](../../agents/critic.md). Do not edit files during a challenge.

## Workflow

1. **Write a self-contained brief:** The subagent cannot see this conversation. Include:
   * Exact file paths, proposal sections, or `git diff` scope.
   * Claims, invariants, and edge cases to test (zero sync DB I/O on hot path, `SemaphoreSlim(1, 1)` deadlock/contention, PostgreSignalR `ChannelRouting.Shared` & `< 1 KB` NOTIFY budget, single-owner `RoomTickHostedService` multi-replica failover, Damerau-Levenshtein & decay math, reconnect resync, mobile Safari audio/WebSockets).
   * Do **not** include your own opinion so you do not anchor the critic.
2. **Invoke the critic subagent:** Use `define_subagent` with the system prompt in `.agents/agents/critic.md` (`EnableWriteTools: false`) and `invoke_subagent` (or `research` subagent for read-only review).
3. **Weigh the findings:** Verify each finding against the actual code/schema, drop false positives, and report Blocking, Significant, and Minor findings with recommended next steps.
