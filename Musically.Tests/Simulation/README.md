# Shelf Index: `Musically.Tests/Simulation`

Deterministic, seeded property/chaos simulation harness driving Musically's pure `Decide*` decisions and Layer `0` `RoomEventReducer.Apply` / `RoomEventStream.Replay` engine without database or SignalR overhead.

| File | Purpose | Status |
|---|---|---|
| `SimulationClock.cs` | Monotonic zero-wall-clock `TimeProvider` advancing millisecond steps cleanly | Active |
| `RoomInvariantChecker.cs` | Per-step FSM, sequence, reveal monotonicity/schedule parity, score, kick, queue, and replay parity assertions (`Seed`/`Step` failure diagnostics) | Active |
| `SimulationActionExecutor.cs` | Seeded PRNG action driver covering guesses, cooldowns, ticks, backward/forward drift spikes, disconnects/timeouts, and mid-game crash+replay | Active |
| `SimulationControlActions.cs` | Seeded simulation helpers for mid-game queue mutations, live room options, and moderation adjust/kick actions | Active |
| `RoomSimulationRunner.cs` | Executes a single seeded room lifecycle to `Finished` and verifies full replay equivalence | Active |
| `RoomDeterministicSimulationTests.cs` | CI tests verifying `1,000` seeded runs in `< 5 s`, bitwise same-seed determinism, and drift/disconnect storm stability | Active |

> Architecture & future `#55`/`#56` extension guide: [`.docs/architecture/simulation-harness.md`](../../.docs/architecture/simulation-harness.md).
