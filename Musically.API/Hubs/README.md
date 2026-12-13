# Shelf Index: `Musically.API/Hubs`

## Directory Mission
Thin SignalR boundary (`GameHub` partials), exception translation filter (`GameHubExceptionFilter`), and canonical SignalR group/limit naming (`GameGroupNames`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GameHub.cs` | Core `GameHub` partial covering room creation/join, display tokens, room options, finish, disconnect, and identity helpers | Active |
| `GameHub.Gameplay.cs` | `GameHub` partial delegating round/song progression, Stage reveal signals, playback transport, and guess RPCs | Active |
| `GameHub.QueueAndModeration.cs` | `GameHub` partial delegating within-round queue editor and public-ID player moderation RPCs | Active |
| `GameHubExceptionFilter.cs` | `IHubFilter` translating `ArgumentException`/`InvalidOperationException` verbatim into `HubException` and guarding teardown | Active |
| `GameGroupNames.cs` | Group name builders (`HostGroup`, `DisplayGroup`, `PlayersGroup`, `RoomGroup`) and leaderboard cap constants | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
