# `Musically.API/Game/Events` — Shelf Index

Pure Layer `0` immutable room event log and deterministic left-fold reducer (`NamespaceLayer = 0`).

- [RoomEvent.cs](RoomEvent.cs) — C# 15 discriminated union `RoomEvent(...)` unifying all causal lifecycle, gameplay, and control event records.
- [RoomLifecycleEvents.cs](RoomLifecycleEvents.cs) — Room creation, host/display join & token recovery, player join/claim/disconnect, and game finish events.
- [RoomGameplayEvents.cs](RoomGameplayEvents.cs) — Round start, playback start/pause/resume/drift, reveal batches, guess cooldowns, part solves, round completion, and auto-advance timer events.
- [RoomControlEvents.cs](RoomControlEvents.cs) — Live room options, moderation score adjustments/kicks, queue edits, playlist swaps, and queue-shrink finalization events.
- [RoomEventEnvelope.cs](RoomEventEnvelope.cs) — Ordered (`Seq`), timestamped (`OccurredAtUtc`), versioned (`SchemaVersion`) envelope record.
- [RoomEventReducer.cs](RoomEventReducer.cs) — Pure static `Apply(RoomRuntimeState, RoomEventEnvelope)` dispatcher delegating to domain appliers with zero DB/I/O or `UtcNow`.
- [RoomLifecycleEventApplier.cs](RoomLifecycleEventApplier.cs) — Pure state appliers for lifecycle events.
- [RoomGameplayEventApplier.cs](RoomGameplayEventApplier.cs) — Pure state appliers for gameplay & timing events (reconstructing `RoomRoundConfig` deterministically from `RevealSeed`).
- [RoomControlEventApplier.cs](RoomControlEventApplier.cs) — Pure state appliers for options, moderation, and round queue events.
- [RoomEventStream.cs](RoomEventStream.cs) — Per-room append-and-apply log plus `Replay(IEnumerable<RoomEventEnvelope>)` via `events.Aggregate(...)`.
- [RoomEventSerializer.cs](RoomEventSerializer.cs) — Versioned JSON codec mapping causal `RoomEvent` payloads while redacting plaintext display tokens before persistence.
- [RoomSnapshot.cs](RoomSnapshot.cs) — `RoomRuntimeSnapshot` records and `RoomSnapshotMapper.Capture` / `Restore` for snapshot+tail recovery.
- [GameTapeReplayBuilder.cs](GameTapeReplayBuilder.cs) — Pure Layer `0` left-fold builder turning causal `RoomEventEnvelope` streams into public-safe `GameTapeReplayDto` timelines with deterministically derived reveals (`ReplaySeed`).
- [GameTapeAccumulator.cs](GameTapeAccumulator.cs) — Internal round/offset accumulation helper (`MaxNonPlayingGapMs = 1000`) backing `GameTapeReplayBuilder`.
