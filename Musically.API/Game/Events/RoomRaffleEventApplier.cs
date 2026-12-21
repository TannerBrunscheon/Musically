using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Raffles;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure deterministic event appliers for drink raffle ticket minting, draws, claims, hand-outs, and voids.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure RoomEvent applier for drink raffles")]
internal static class RoomRaffleEventApplier
{
    public static void ApplyTicketsMinted(RoomRuntimeState state, RaffleTicketsMintedEvent evt)
    {
        string songKey = $"{evt.GameRoundNumber}:{evt.SongNumber}:{evt.RoundId:D}";
        state.Raffles.MintedSongKeys.Add(songKey);

        foreach (MintedRaffleTicketRecord rec in evt.Tickets)
        {
            if (state.Raffles.Tickets.Any(t => t.TicketNumber == rec.TicketNumber))
            {
                continue;
            }

            state.Raffles.Tickets.Add(new RaffleTicketEntry
            {
                TicketNumber = rec.TicketNumber,
                PlayerSessionId = rec.PlayerSessionId,
                PublicPlayerId = rec.PublicPlayerId,
                DisplayName = rec.DisplayName,
                RuleKey = rec.RuleKey,
                ReasonLabel = rec.ReasonLabel,
                GameRoundNumber = rec.GameRoundNumber,
                SongNumber = rec.SongNumber,
                TeamId = rec.TeamId,
                Status = RaffleTicketStatus.Active
            });

            if (rec.TicketNumber >= state.Raffles.NextTicketNumber)
            {
                state.Raffles.NextTicketNumber = rec.TicketNumber + 1;
            }
        }
    }

    public static void ApplyDrawStarted(
        RoomRuntimeState state,
        RoomEventEnvelope env,
        RaffleDrawStartedEvent evt)
    {
        state.Raffles.ActiveDraw = new RaffleActiveDrawState
        {
            DrawId = evt.DrawId,
            Status = RaffleDrawStatus.Spinning,
            WinningTicketNumber = evt.WinningTicketNumber,
            EligibleTicketCount = evt.EligibleTicketCount,
            EligiblePlayerCount = evt.EligiblePlayerCount,
            SpinDurationMs = evt.SpinDurationMs,
            SpinSeed = evt.SpinSeed,
            StartedAtUtc = env.OccurredAtUtc
        };
    }

    public static void ApplyDrawWinnerRevealed(RoomRuntimeState state, RaffleDrawWinnerRevealedEvent evt)
    {
        if (state.Raffles.ActiveDraw is { } draw && draw.DrawId == evt.DrawId)
        {
            draw.Status = RaffleDrawStatus.PendingClaim;
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == evt.WinningTicketNumber);
        if (ticket is not null && ticket.Status == RaffleTicketStatus.Active)
        {
            ticket.Status = RaffleTicketStatus.WonPendingClaim;
        }
    }

    public static void ApplyTicketClaimed(RoomRuntimeState state, RaffleTicketClaimedEvent evt)
    {
        if (state.Raffles.ActiveDraw is { } draw && draw.DrawId == evt.DrawId)
        {
            draw.Status = RaffleDrawStatus.Claimed;
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == evt.TicketNumber);
        if (ticket is not null)
        {
            ticket.Status = RaffleTicketStatus.Claimed;
        }
    }

    public static void ApplyDrawResolved(RoomRuntimeState state, RaffleDrawResolvedEvent evt)
    {
        if (state.Raffles.ActiveDraw is { } draw && draw.DrawId == evt.DrawId)
        {
            draw.Status = RaffleDrawStatus.HandedOut;
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == evt.TicketNumber);
        if (ticket is not null)
        {
            ticket.Status = RaffleTicketStatus.HandedOut;
        }

        state.Raffles.ExcludedPlayerIds.Add(evt.PublicPlayerId);
        if (evt.TeamId.HasValue)
        {
            state.Raffles.ExcludedTeamIds.Add(evt.TeamId.Value);
        }
    }

    public static void ApplyDrawVoided(RoomRuntimeState state, RaffleDrawVoidedEvent evt)
    {
        if (state.Raffles.ActiveDraw is { } draw && draw.DrawId == evt.DrawId)
        {
            draw.Status = RaffleDrawStatus.Voided;
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == evt.TicketNumber);
        if (ticket is not null)
        {
            ticket.Status = RaffleTicketStatus.Voided;
        }
    }
}
