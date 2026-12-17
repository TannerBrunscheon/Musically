# Shelf Index: `Musically.API/Hubs`

## Directory Mission
Thin SignalR boundary (`GameHub` partials), exception translation filter (`GameHubExceptionFilter`), connection binding registry (`ConnectionBindingRegistry`, `ConnectionBinding`), outbound adapter (`RoomBroadcaster`), and group naming (`GameGroupNames`).

## File Registry

| File | Purpose | Status |
|---|---|---|
| `GameHub.cs` | Core `GameHub` partial covering open-room lookup/close (`GetActiveHostRoom` / `CloseOpenHostRoom`), room creation/replacement (`CreateGameRoom` / `ReplaceAndCreateGameRoom`, default `totalRounds = 3`), join, display tokens, room options, finish, disconnect, and identity helpers | Active |
| `GameHub.Gameplay.cs` | `GameHub` partial delegating round/song progression, Stage reveal signals, playback transport, and guess RPCs | Active |
| `GameHub.QueueAndModeration.cs` | `GameHub` partial delegating within-round queue editor and public-ID player moderation RPCs | Active |
| `GameHubExceptionFilter.cs` | `IHubFilter` translating `ArgumentException`/`InvalidOperationException` verbatim into `HubException` and guarding teardown | Active |
| `GameGroupNames.cs` | SignalR group name builders only (`HostGroup`, `DisplayGroup`, `PlayersGroup`, `NormalizeRoomCode`); domain callers route through `RoomDomainRules` | Active |
| `ConnectionBinding.cs` | Node-local transport connection binding record (`RoomCode`, `Role`, `PlayerSessionId`) | Active |
| `ConnectionBindingRegistry.cs` | Thread-safe SignalR connection-to-room binding registry for Edge hubs | Active |
| `RoomBroadcaster.cs` | Semantic `IGameClient` group/client broadcaster and chunked reveal dispatcher | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only files in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
