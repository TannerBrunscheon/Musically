using Musically.API.Contracts;

namespace Musically.API.Game.Grains;

/// <summary>
/// Partial class hosting drink raffle RPCs so <see cref="RoomGrain"/> stays within the 500-line ceiling.
/// </summary>
internal sealed partial class RoomGrain
{
    public Task<RaffleHostLedgerDto> GetHostRaffleStateAsync(Guid hostUserId, string hostToken)
    {
        RoomGrainRaffleHandler handler = new(rounds.Broadcaster, timeProvider);
        return Task.FromResult(handler.GetHostRaffleState(RequireState(), hostUserId, hostToken));
    }

    public async Task<RaffleDrawPublicDto> DrawRaffleTicketAsync(Guid hostUserId, string hostToken)
    {
        RoomGrainRaffleHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.DrawTicketAsync(RequireState(), hostUserId, hostToken, SyncTimers);
    }

    public async Task<RaffleDrawPublicDto> ClaimRaffleTicketAsync(string normalizedPlayerSessionId, int ticketNumber)
    {
        RoomGrainRaffleHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.ClaimTicketAsync(RequireState(), normalizedPlayerSessionId, ticketNumber, SyncTimers);
    }

    public async Task<RaffleDrawPublicDto> MarkRaffleTokenHandedOutAsync(Guid hostUserId, string hostToken)
    {
        RoomGrainRaffleHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.MarkTokenHandedOutAsync(RequireState(), hostUserId, hostToken, SyncTimers);
    }

    public async Task<RaffleDrawPublicDto> VoidRaffleDrawAsync(Guid hostUserId, string hostToken)
    {
        RoomGrainRaffleHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.VoidDrawAsync(RequireState(), hostUserId, hostToken, SyncTimers);
    }
}
