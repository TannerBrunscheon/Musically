using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Raffles;
using Musically.API.Game.Shared;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal handler for drink raffle draws, claims, hand-outs, voids, and spin-tick transitions.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain drink raffle handler")]
internal sealed class RoomGrainRaffleHandler(
    RoomBroadcaster broadcaster,
    GameTimeProvider timeProvider)
{
    public RaffleHostLedgerDto GetHostRaffleState(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        return state.Raffles.BuildHostLedger(state);
    }

    public async Task<RaffleDrawPublicDto> DrawTicketAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Action syncTickTimer)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RaffleDrawPublicDto draw = RaffleDecisions.DecideDrawTicket(state, timeProvider.GetUtcNow());
        syncTickTimer();
        await BroadcastDrawAndLedgerAsync(state, draw);
        return draw;
    }

    public async Task<RaffleDrawPublicDto> ClaimTicketAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        int ticketNumber,
        Action syncTickTimer)
    {
        RaffleDrawPublicDto draw = RaffleDecisions.DecideClaimTicket(
            state,
            normalizedPlayerSessionId,
            ticketNumber,
            timeProvider.GetUtcNow());
        syncTickTimer();
        await BroadcastDrawAndLedgerAsync(state, draw);
        return draw;
    }

    public async Task<RaffleDrawPublicDto> MarkTokenHandedOutAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Action syncTickTimer)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RaffleDrawPublicDto draw = RaffleDecisions.DecideMarkHandedOut(state, timeProvider.GetUtcNow());
        syncTickTimer();
        await BroadcastDrawAndLedgerAsync(state, draw);
        return draw;
    }

    public async Task<RaffleDrawPublicDto> VoidDrawAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Action syncTickTimer)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RaffleDrawPublicDto draw = RaffleDecisions.DecideVoidDraw(state, timeProvider.GetUtcNow());
        syncTickTimer();
        await BroadcastDrawAndLedgerAsync(state, draw);
        return draw;
    }

    public async Task TryAdvanceSpinTickAsync(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        Action syncTickTimer)
    {
        RaffleDrawPublicDto? revealed = RaffleDecisions.EvaluateDrawSpinTick(state, nowUtc);
        if (revealed is not null)
        {
            syncTickTimer();
            await BroadcastDrawAndLedgerAsync(state, revealed);
        }
    }

    public static async Task BroadcastMintedTicketsAsync(
        RoomBroadcaster broadcaster,
        RoomRuntimeState state,
        IReadOnlyList<MintedRaffleTicketRecord>? mintedTickets)
    {
        if (mintedTickets is not { Count: > 0 })
        {
            return;
        }

        string[] recipientSessions = mintedTickets
            .Select(t => t.PlayerSessionId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (string sessionId in recipientSessions)
        {
            if (!state.PlayersBySessionId.TryGetValue(sessionId, out RoomPlayerState? player) ||
                player.ConnectionIds.Count == 0)
            {
                continue;
            }

            RaffleTicketAwardNotificationDto? notification =
                RaffleDecisions.BuildPlayerAwardNotification(state, sessionId, mintedTickets);
            if (notification is null)
            {
                continue;
            }

            foreach (string connId in player.ConnectionIds)
            {
                await broadcaster.Client(connId).RaffleTicketsAwarded(notification);
            }
        }

        await broadcaster.Host(state.RoomCode).RaffleHostLedgerUpdated(state.Raffles.BuildHostLedger(state));
    }

    private async Task BroadcastDrawAndLedgerAsync(RoomRuntimeState state, RaffleDrawPublicDto draw)
    {
        await broadcaster.Room(state.RoomCode).RaffleDrawUpdated(draw);
        await broadcaster.Host(state.RoomCode).RaffleHostLedgerUpdated(state.Raffles.BuildHostLedger(state));
    }
}
