using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Raffles;

/// <summary>
/// [Layer 2] Pure decision helpers for drink raffle ticket minting, draws, spin ticks, claims, hand-outs, and voids.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure drink raffle state decisions")]
public static class RaffleDecisions
{
    public static RaffleTicketAwardNotificationDto? BuildPlayerAwardNotification(
        RoomRuntimeState state,
        string playerSessionId,
        IReadOnlyList<MintedRaffleTicketRecord> mintedForSong)
    {
        MintedRaffleTicketRecord[] mine = mintedForSong
            .Where(t => string.Equals(t.PlayerSessionId, playerSessionId, StringComparison.Ordinal))
            .ToArray();
        if (mine.Length == 0)
        {
            return null;
        }

        int totalActive = state.Raffles.Tickets.Count(t =>
            string.Equals(t.PlayerSessionId, playerSessionId, StringComparison.Ordinal) &&
            t.Status == RaffleTicketStatus.Active);

        RaffleTicketDto[] dtos = mine.Select(t => new RaffleTicketDto(
            t.TicketNumber,
            t.PublicPlayerId,
            t.DisplayName,
            t.RuleKey,
            t.ReasonLabel,
            t.GameRoundNumber,
            t.SongNumber,
            RaffleTicketStatus.Active,
            t.TeamId)).ToArray();

        string reasons = string.Join(", ", mine.Select(m => m.ReasonLabel).Distinct());
        string label = mine.Length == 1 ? "Raffle Ticket" : "Raffle Tickets";
        return new RaffleTicketAwardNotificationDto(
            dtos,
            totalActive,
            $"+{mine.Length} {label}! ({reasons})");
    }

    public static IReadOnlyList<MintedRaffleTicketRecord> MintTicketsForCompletedSong(
        RoomRuntimeState state,
        Guid roundId,
        int gameRoundNumber,
        int songNumber,
        DateTimeOffset nowUtc)
    {
        if (state.Options.Raffles is not { Enabled: true } raffleOptions)
        {
            return [];
        }

        string songKey = $"{gameRoundNumber}:{songNumber}:{roundId:D}";
        if (state.Raffles.MintedSongKeys.Contains(songKey))
        {
            return [];
        }

        int maxSongScore = state.PlayersBySessionId.Values
            .Select(p => p.CurrentSongScore)
            .DefaultIfEmpty(0)
            .Max();

        List<RafflePlayerSongContext> contexts = new(state.PlayersBySessionId.Count);
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            bool submittedRealGuess =
                (state.GuessAttemptsBySessionId.TryGetValue(player.PlayerSessionId, out int attempts) && attempts > 0) ||
                state.SolvedTitlePlayers.ContainsKey(player.PlayerSessionId) ||
                state.SolvedArtistPlayers.ContainsKey(player.PlayerSessionId);

            bool isTopScorer = maxSongScore > 0 && player.CurrentSongScore == maxSongScore;
            contexts.Add(new RafflePlayerSongContext(
                player.PlayerSessionId,
                player.PublicPlayerId,
                player.DisplayName,
                player.CurrentSongScore,
                submittedRealGuess,
                isTopScorer,
                TeamId: player.TeamId));
        }

        IReadOnlyList<RaffleTicketAwardCandidate> candidates =
            RaffleRuleEvaluator.EvaluateSong(raffleOptions, gameRoundNumber, songNumber, contexts);
        if (candidates.Count == 0)
        {
            return [];
        }

        List<MintedRaffleTicketRecord> minted = [];
        int nextNumber = state.Raffles.NextTicketNumber;
        foreach (RaffleTicketAwardCandidate candidate in candidates)
        {
            for (int i = 0; i < candidate.TicketCount; i++)
            {
                minted.Add(new MintedRaffleTicketRecord(
                    nextNumber++,
                    candidate.PlayerSessionId,
                    candidate.PublicPlayerId,
                    candidate.DisplayName,
                    candidate.RuleKey,
                    candidate.ReasonLabel,
                    gameRoundNumber,
                    songNumber,
                    candidate.TeamId));
            }
        }

        state.RecordAndApplyEvent(
            new RaffleTicketsMintedEvent(roundId, gameRoundNumber, songNumber, minted),
            nowUtc);

        return minted;
    }

    public static RaffleDrawPublicDto DecideDrawTicket(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        int? forcedWinnerIndex = null)
    {
        if (!state.IsSummaryOrFinishedPhase)
        {
            throw new InvalidOperationException("Drink raffle tickets can only be drawn between songs/rounds or at Game End.");
        }

        if (state.Raffles.IsDrawBlockingAutoAdvance)
        {
            throw new InvalidOperationException("Resolve or void the active raffle draw before starting another draw.");
        }

        IReadOnlyList<RaffleTicketEntry> eligible = state.Raffles.GetEligibleTickets(state);
        if (eligible.Count == 0)
        {
            throw new InvalidOperationException("No connected, eligible players hold active raffle tickets.");
        }

        int winnerIdx = forcedWinnerIndex.HasValue
            ? Math.Clamp(forcedWinnerIndex.Value, 0, eligible.Count - 1)
            : RandomNumberGenerator.GetInt32(0, eligible.Count);
        RaffleTicketEntry winningTicket = eligible[winnerIdx];
        int eligiblePlayerCount = eligible.Select(t => t.PublicPlayerId).Distinct().Count();
        Guid drawId = Guid.NewGuid();
        int spinDurationMs = state.ScoreboardRevealIntervalMs <= 0 ? 0 : RoomRaffleState.DefaultSpinDurationMs;
        int spinSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);

        state.RecordAndApplyEvent(
            new RaffleDrawStartedEvent(
                drawId,
                winningTicket.TicketNumber,
                eligible.Count,
                eligiblePlayerCount,
                spinDurationMs,
                spinSeed),
            nowUtc);

        if (spinDurationMs == 0)
        {
            state.RecordAndApplyEvent(
                new RaffleDrawWinnerRevealedEvent(drawId, winningTicket.TicketNumber),
                nowUtc);
        }

        return state.Raffles.BuildPublicDraw()!;
    }

    public static RaffleDrawPublicDto? EvaluateDrawSpinTick(
        RoomRuntimeState state,
        DateTimeOffset nowUtc)
    {
        RaffleActiveDrawState? draw = state.Raffles.ActiveDraw;
        if (draw is null || draw.Status != RaffleDrawStatus.Spinning)
        {
            return null;
        }

        if ((nowUtc - draw.StartedAtUtc).TotalMilliseconds < draw.SpinDurationMs)
        {
            return null;
        }

        state.RecordAndApplyEvent(
            new RaffleDrawWinnerRevealedEvent(draw.DrawId, draw.WinningTicketNumber),
            nowUtc);
        return state.Raffles.BuildPublicDraw();
    }

    public static RaffleDrawPublicDto DecideClaimTicket(
        RoomRuntimeState state,
        string callerSessionId,
        int ticketNumber,
        DateTimeOffset nowUtc)
    {
        RaffleActiveDrawState? draw = state.Raffles.ActiveDraw;
        if (draw is null || draw.Status != RaffleDrawStatus.PendingClaim || draw.WinningTicketNumber != ticketNumber)
        {
            throw new InvalidOperationException("No matching winning raffle ticket is awaiting claim.");
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == ticketNumber);
        if (ticket is null || !string.Equals(ticket.PlayerSessionId, callerSessionId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only the winning player can claim this raffle ticket.");
        }

        state.RecordAndApplyEvent(
            new RaffleTicketClaimedEvent(draw.DrawId, ticket.TicketNumber, ticket.PublicPlayerId),
            nowUtc);

        return state.Raffles.BuildPublicDraw()!;
    }

    public static RaffleDrawPublicDto DecideMarkHandedOut(
        RoomRuntimeState state,
        DateTimeOffset nowUtc)
    {
        RaffleActiveDrawState? draw = state.Raffles.ActiveDraw;
        if (draw is null || draw.Status is not (RaffleDrawStatus.PendingClaim or RaffleDrawStatus.Claimed))
        {
            throw new InvalidOperationException("There is no pending raffle winner to mark as handed out.");
        }

        RaffleTicketEntry? ticket = state.Raffles.Tickets.FirstOrDefault(t => t.TicketNumber == draw.WinningTicketNumber);
        if (ticket is null)
        {
            throw new InvalidOperationException("Winning raffle ticket was not found.");
        }

        state.RecordAndApplyEvent(
            new RaffleDrawResolvedEvent(draw.DrawId, ticket.TicketNumber, ticket.PublicPlayerId, ticket.TeamId),
            nowUtc);

        return state.Raffles.BuildPublicDraw()!;
    }

    public static RaffleDrawPublicDto DecideVoidDraw(
        RoomRuntimeState state,
        DateTimeOffset nowUtc)
    {
        RaffleActiveDrawState? draw = state.Raffles.ActiveDraw;
        if (draw is null || draw.Status is not (RaffleDrawStatus.Spinning or RaffleDrawStatus.PendingClaim or RaffleDrawStatus.Claimed))
        {
            throw new InvalidOperationException("There is no active raffle draw to void.");
        }

        state.RecordAndApplyEvent(
            new RaffleDrawVoidedEvent(draw.DrawId, draw.WinningTicketNumber),
            nowUtc);

        return state.Raffles.BuildPublicDraw()!;
    }
}
