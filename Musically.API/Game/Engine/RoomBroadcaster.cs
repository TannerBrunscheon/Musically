using Microsoft.AspNetCore.SignalR;
using Musically.API.Contracts;
using Musically.API.Hubs;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Wraps <see cref="IHubContext{THub, T}"/> group/connection routing and chunked reveal broadcasting.
/// Always invoked outside state-mutation critical steps.
/// </summary>
[EngineLayer(EngineTier.Kernel, "SignalR group and reveal batch broadcaster")]
public sealed class RoomBroadcaster(IHubContext<GameHub, IGameClient> hubContext)
{
    public const int RevealBatchChunkSize = 20;

    public IGameClient Room(string roomCode) =>
        hubContext.Clients.Groups(
            GameGroupNames.HostGroup(roomCode),
            GameGroupNames.DisplayGroup(roomCode),
            GameGroupNames.PlayersGroup(roomCode));

    public IGameClient Host(string roomCode) =>
        hubContext.Clients.Group(GameGroupNames.HostGroup(roomCode));

    public IGameClient Display(string roomCode) =>
        hubContext.Clients.Group(GameGroupNames.DisplayGroup(roomCode));

    public IGameClient HostAndDisplay(string roomCode) =>
        hubContext.Clients.Groups(
            GameGroupNames.HostGroup(roomCode),
            GameGroupNames.DisplayGroup(roomCode));

    public IGameClient Players(string roomCode) =>
        hubContext.Clients.Group(GameGroupNames.PlayersGroup(roomCode));

    public IGameClient Client(string connectionId) =>
        hubContext.Clients.Client(connectionId);

    public Task AddToGroupAsync(
        string connectionId,
        string groupName,
        CancellationToken cancellationToken = default) =>
        hubContext.Groups.AddToGroupAsync(connectionId, groupName, cancellationToken);

    public Task RemoveFromGroupAsync(
        string connectionId,
        string groupName,
        CancellationToken cancellationToken = default) =>
        hubContext.Groups.RemoveFromGroupAsync(connectionId, groupName, cancellationToken);

    public async Task BroadcastRevealChunksAsync(
        string roomCode,
        Guid roundId,
        List<CharRevealDto> reveals)
    {
        ArgumentNullException.ThrowIfNull(reveals);
        IGameClient targets = Room(roomCode);

        for (int offset = 0; offset < reveals.Count; offset += RevealBatchChunkSize)
        {
            int count = Math.Min(RevealBatchChunkSize, reveals.Count - offset);
            CharRevealDto[] chunk = new CharRevealDto[count];
            reveals.CopyTo(offset, chunk, 0, count);
            await targets.RevealCharacters(roundId, chunk);
        }
    }
}
