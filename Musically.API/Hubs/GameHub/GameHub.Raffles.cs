using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    [Authorize]
    public Task<RaffleHostLedgerDto> GetHostRaffleState(string roomCode, string hostToken)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).GetHostRaffleStateAsync(RequireUserId(), hostToken);
    }

    [Authorize]
    public Task<RaffleDrawPublicDto> DrawRaffleTicket(string roomCode, string hostToken)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).DrawRaffleTicketAsync(RequireUserId(), hostToken);
    }

    public Task<RaffleDrawPublicDto> ClaimRaffleTicket(string roomCode, string playerSessionId, int ticketNumber)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).ClaimRaffleTicketAsync(sid, ticketNumber);
    }

    [Authorize]
    public Task<RaffleDrawPublicDto> MarkRaffleTokenHandedOut(string roomCode, string hostToken)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).MarkRaffleTokenHandedOutAsync(RequireUserId(), hostToken);
    }

    [Authorize]
    public Task<RaffleDrawPublicDto> VoidRaffleDraw(string roomCode, string hostToken)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).VoidRaffleDrawAsync(RequireUserId(), hostToken);
    }
}
