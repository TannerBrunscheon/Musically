# Shelf Index: `Musically.API/Hubs`

## Directory Mission
Thin SignalR boundary (`GameHub/` partials), exception translation filter (`GameHubExceptionFilter`), connection binding registry (`ConnectionBindingRegistry`, `ConnectionBinding`), and outbound adapter (`RoomBroadcaster`). Room group names are constructed by Layer `0` `RoomDomainRules` (`HostGroup`, `DisplayGroup`, `PlayersGroup`).

## File & Folder Registry

| File / Folder | Purpose | Status |
|---|---|---|
| [`GameHub/`](GameHub/) | `GameHub.cs` (lifecycle/join/options/finish), `GameHub.Gameplay.cs` (rounds/playback/guess/pass), `GameHub.QueueAndModeration.cs` (queue/rounds + direct `IRoomGrain` moderation RPCs), `GameHub.Raffles.cs` (drink raffle RPCs) | Active |
| `GameHubExceptionFilter.cs` | `IHubFilter` translating `ArgumentException`/`InvalidOperationException` verbatim into `HubException` and guarding teardown | Active |
| `ConnectionBinding.cs` | Node-local transport connection binding record (`RoomCode`, `Role`, `PlayerSessionId`) | Active |
| `ConnectionBindingRegistry.cs` | Thread-safe SignalR connection-to-room binding registry for Edge hubs | Active |
| `RoomBroadcaster.cs` | Semantic `IGameClient` group/client broadcaster and chunked reveal dispatcher | Active |

> **Note to AI**: This is a local index — the project holds more files than these, though these are the only items in this specific directory. For a file not listed here, consult the Master Floor Map at [`.docs/README.md`](../../.docs/README.md).
