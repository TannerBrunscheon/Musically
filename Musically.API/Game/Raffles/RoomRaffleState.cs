using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Internal mutable record for a single event-sourced raffle ticket.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Mutable room raffle ticket entry")]
public sealed class RaffleTicketEntry
{
    public required int TicketNumber { get; init; }
    public required string PlayerSessionId { get; init; }
    public required Guid PublicPlayerId { get; init; }
    public required string DisplayName { get; init; }
    public required string RuleKey { get; init; }
    public required string ReasonLabel { get; init; }
    public required int GameRoundNumber { get; init; }
    public required int SongNumber { get; init; }
    public Guid? TeamId { get; init; }
    public RaffleTicketStatus Status { get; set; } = RaffleTicketStatus.Active;

    public RaffleTicketDto ToDto() =>
        new(
            TicketNumber,
            PublicPlayerId,
            DisplayName,
            RuleKey,
            ReasonLabel,
            GameRoundNumber,
            SongNumber,
            Status,
            TeamId);
}

/// <summary>
/// [Layer 0] Internal state for the active raffle draw. Winner ticket number stays private until revealed.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Mutable active raffle draw state")]
public sealed class RaffleActiveDrawState
{
    public required Guid DrawId { get; init; }
    public required RaffleDrawStatus Status { get; set; }
    public required int WinningTicketNumber { get; init; }
    public required int EligibleTicketCount { get; init; }
    public required int EligiblePlayerCount { get; init; }
    public required int SpinDurationMs { get; init; }
    public required int SpinSeed { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
}

/// <summary>
/// [Layer 0] Event-sourced drink raffle state owned by <see cref="RoomRuntimeState"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Event-sourced room raffle state")]
public sealed class RoomRaffleState
{
    public const int DefaultSpinDurationMs = 3500;

    public List<RaffleTicketEntry> Tickets { get; } = [];
    public int NextTicketNumber { get; set; } = 1;
    public HashSet<Guid> ExcludedPlayerIds { get; } = [];
    public HashSet<Guid> ExcludedTeamIds { get; } = [];
    public HashSet<string> MintedSongKeys { get; } = [];
    public RaffleActiveDrawState? ActiveDraw { get; set; }

    public bool IsDrawBlockingAutoAdvance =>
        ActiveDraw is { Status: RaffleDrawStatus.Spinning or RaffleDrawStatus.PendingClaim or RaffleDrawStatus.Claimed };

    public IReadOnlyList<RaffleTicketEntry> GetEligibleTickets(RoomRuntimeState room)
    {
        List<RaffleTicketEntry> eligible = [];
        foreach (RaffleTicketEntry ticket in Tickets)
        {
            if (ticket.Status != RaffleTicketStatus.Active)
            {
                continue;
            }

            if (ExcludedPlayerIds.Contains(ticket.PublicPlayerId))
            {
                continue;
            }

            if (ticket.TeamId.HasValue && ExcludedTeamIds.Contains(ticket.TeamId.Value))
            {
                continue;
            }

            if (room.KickedSessionIds.Contains(ticket.PlayerSessionId))
            {
                continue;
            }

            if (!room.PlayersBySessionId.TryGetValue(ticket.PlayerSessionId, out RoomPlayerState? player) ||
                player.ConnectionIds.Count == 0)
            {
                continue;
            }

            eligible.Add(ticket);
        }

        return eligible;
    }

    public RaffleDrawPublicDto? BuildPublicDraw()
    {
        if (ActiveDraw is not { } draw)
        {
            return null;
        }

        bool revealWinner = draw.Status != RaffleDrawStatus.Spinning;
        RaffleTicketEntry? winner = revealWinner
            ? Tickets.FirstOrDefault(t => t.TicketNumber == draw.WinningTicketNumber)
            : null;

        return new RaffleDrawPublicDto(
            draw.DrawId,
            draw.Status,
            draw.EligibleTicketCount,
            draw.EligiblePlayerCount,
            draw.SpinDurationMs,
            draw.SpinSeed,
            revealWinner ? draw.WinningTicketNumber : null,
            winner?.PublicPlayerId,
            winner?.DisplayName,
            winner?.ReasonLabel,
            winner?.TeamId);
    }

    public IReadOnlyList<RaffleTicketDto> BuildCallerTickets(string? playerSessionId)
    {
        if (string.IsNullOrWhiteSpace(playerSessionId))
        {
            return [];
        }

        return Tickets
            .Where(t => string.Equals(t.PlayerSessionId, playerSessionId, StringComparison.Ordinal))
            .OrderByDescending(t => t.TicketNumber)
            .Select(t => t.ToDto())
            .ToArray();
    }

    public RaffleHostLedgerDto BuildHostLedger(RoomRuntimeState room)
    {
        IReadOnlyList<RaffleTicketEntry> eligible = GetEligibleTickets(room);
        int eligiblePlayers = eligible.Select(t => t.PublicPlayerId).Distinct().Count();
        RaffleTicketDto[] allDtos = Tickets
            .OrderByDescending(t => t.TicketNumber)
            .Select(t => t.ToDto())
            .ToArray();

        return new RaffleHostLedgerDto(
            allDtos,
            [.. ExcludedPlayerIds],
            [.. ExcludedTeamIds],
            eligible.Count,
            eligiblePlayers,
            BuildPublicDraw());
    }
}
