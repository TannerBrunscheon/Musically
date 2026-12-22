using Microsoft.AspNetCore.SignalR;
using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.API.Hubs;

/// <summary>
/// Edge adapter wrapping <see cref="IHubContext{THub, T}"/> group/connection routing and chunked reveal broadcasting.
/// </summary>
public sealed class RoomBroadcaster(IHubContext<GameHub, IGameClient> hubContext)
{
    public const int RevealBatchChunkSize = 20;

    public IGameClient Room(string roomCode) =>
        hubContext.Clients.Groups(
            RoomDomainRules.HostGroup(roomCode),
            RoomDomainRules.DisplayGroup(roomCode),
            RoomDomainRules.PlayersGroup(roomCode));

    public IGameClient Host(string roomCode) =>
        hubContext.Clients.Group(RoomDomainRules.HostGroup(roomCode));

    public IGameClient Display(string roomCode) =>
        hubContext.Clients.Group(RoomDomainRules.DisplayGroup(roomCode));

    public IGameClient HostAndDisplay(string roomCode) =>
        hubContext.Clients.Groups(
            RoomDomainRules.HostGroup(roomCode),
            RoomDomainRules.DisplayGroup(roomCode));

    public IGameClient HostAndPlayers(string roomCode) =>
        hubContext.Clients.Groups(
            RoomDomainRules.HostGroup(roomCode),
            RoomDomainRules.PlayersGroup(roomCode));

    public IGameClient Players(string roomCode) =>
        hubContext.Clients.Group(RoomDomainRules.PlayersGroup(roomCode));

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
