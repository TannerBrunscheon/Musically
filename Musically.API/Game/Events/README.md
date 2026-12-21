# `Musically.API/Game/Events` — Shelf Index

Pure Layer `0` immutable room event log and deterministic left-fold reducer (`NamespaceLayer = 0`), organized by domain.

## Root Plumbing
- [RoomEvent.cs](RoomEvent.cs) — C# 15 discriminated union `RoomEvent(...)` unifying all causal lifecycle, gameplay, control, and raffle event records.
- [RoomEventEnvelope.cs](RoomEventEnvelope.cs) — Ordered (`Seq`), timestamped (`OccurredAtUtc`), versioned (`SchemaVersion`) envelope record.
- [RoomEventReducer.cs](RoomEventReducer.cs) — Pure static `Apply(RoomRuntimeState, RoomEventEnvelope)` dispatcher delegating to domain appliers with zero DB/I/O or `UtcNow`.
- [RoomEventStream.cs](RoomEventStream.cs) — Per-room append-and-apply log plus `Replay(IEnumerable<RoomEventEnvelope>)` via `events.Aggregate(...)`.
- [RoomEventSerializer.cs](RoomEventSerializer.cs) — Versioned JSON codec mapping causal `RoomEvent` payloads while redacting plaintext display tokens before persistence.

## Domain Subfolders
- [`Control/`](Control/) — `RoomControlEvents.cs`, `RoomControlEventApplier.cs` (options, moderation, queue edits, dynamic round plans, Stage QR overlay).
- [`Gameplay/`](Gameplay/) — `RoomGameplayEvents.cs`, `RoomGameplayEventApplier.cs` (round start, playback, drift, reveals, solves, pass, reveal steps, auto-advance).
- [`Lifecycle/`](Lifecycle/) — `RoomLifecycleEvents.cs`, `RoomLifecycleEventApplier.cs` (room creation, host/display/player joins, claims, disconnects, finish).
- [`Raffles/`](Raffles/) — `RoomRaffleEvents.cs`, `RoomRaffleEventApplier.cs` (drink raffle ticket minting, draws, claims, hand-outs, voids).
- [`Replay/`](Replay/) — `GameTapeReplayBuilder.cs`, `GameTapeAccumulator.cs` (public-safe post-game timeline reconstruction).
- [`Snapshots/`](Snapshots/) — `RoomSnapshotModels.cs` (checkpoint records & `RoomRaffleSnapshot`), `RoomSnapshotMapper.cs` (`Capture` / `Restore` / v1→v2 upcaster).
