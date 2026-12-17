# Shelf Index: `Musically.API/Game/Rules`

## Directory Mission
Pure, deterministic game rules (free of DB, HTTP, and SignalR I/O) running inside `namespace Musically.API.Game;`.

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GuessMatcher.cs` | Fuzzy/normalized Title and Artist guess matching (Damerau-Levenshtein + tokenization) | Active |
| `RevealScheduleBuilder.cs` | Dual-target progressive character reveal schedule generator | Active |
| `ScoreCalculator.cs` | Absolute speed-decay scoring and Relative 1,000-pt round normalization math | Active |
| `TitleSanitizer.cs` | Track title normalization (remaster, live, feat suffix stripping) | Active |
| `RoomDomainRules.cs` | Domain constants (`MaxLeaderboardEntries`, `MaxSummaryPreviewEntries`, `MaxSongsPerRound`, `RoomGroupPrefix`), room identity/group naming (`HostGroup`, `DisplayGroup`, `PlayersGroup`, `NormalizeRoomCode`), room code validation/generation, and roster capping — sole domain-rule home for Auth/Persistence/Simulation/Grains callers | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../../.docs/README.md).
