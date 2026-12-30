using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure event appliers for Theme Round configuration, FIFO guesses, multi-winner awards, and undo.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Theme Round event appliers")]
public static class RoomThemeEventApplier
{
    public static void ApplyConfigUpdated(RoomRuntimeState state, RoundThemeConfigUpdatedEvent evt)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(evt.GameRoundNumber);
        if (plan is null)
        {
            return;
        }

        plan.IsThemeRound = evt.IsThemeRound;
        plan.SecretThemeAnswer = evt.SecretThemeAnswer;
        plan.ThemeRevealTimingOverride = evt.RevealTimingOverride;
        plan.ThemeRewardTypeOverride = evt.RewardTypeOverride;
    }

    public static void ApplySongDurationUpdated(RoomRuntimeState state, RoundSongDurationUpdatedEvent evt)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(evt.GameRoundNumber);
        if (plan is null)
        {
            return;
        }

        plan.SongDurationSecondsOverride = evt.SongDurationSecondsOverride;
    }

    public static void ApplyGuessSubmitted(
        RoomRuntimeState state,
        RoomEventEnvelope envelope,
        ThemeGuessSubmittedEvent evt)
    {
        if (state.Theme.FindGuess(evt.GuessId) is not null)
        {
            return;
        }

        state.Theme.Guesses.Add(new ThemeGuessEntry
        {
            GuessId = evt.GuessId,
            GameRoundNumber = evt.GameRoundNumber,
            SongNumber = evt.SongNumber,
            PlayerSessionId = evt.PlayerSessionId,
            PlayerId = evt.PlayerId,
            DisplayName = evt.DisplayName,
            TeamId = evt.TeamId,
            TeamName = evt.TeamName,
            GuessText = evt.GuessText,
            SubmittedAtUtc = envelope.OccurredAtUtc
        });
    }

    public static void ApplyWinnerSelected(
        RoomRuntimeState state,
        RoomEventEnvelope envelope,
        ThemeWinnerSelectedEvent evt)
    {
        ThemeGuessEntry? guess = state.Theme.FindGuess(evt.GuessId);
        if (guess is null || guess.IsWinner)
        {
            return;
        }

        guess.IsWinner = true;
        guess.BonusPointsAwarded = evt.BonusPointsAwarded;
        guess.RaffleTicketsAwarded = evt.RaffleTicketsAwarded;
        guess.MintedTicketNumbers.Clear();
        if (evt.MintedTicketNumbers.Count > 0)
        {
            guess.MintedTicketNumbers.AddRange(evt.MintedTicketNumbers);
        }

        if (evt.CloseGuesses)
        {
            state.Theme.GuessesClosedByRound[evt.GameRoundNumber] = true;
        }

        if (evt.BonusPointsAwarded > 0)
        {
            if (state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams &&
                guess.TeamId.HasValue &&
                state.TeamsById.TryGetValue(guess.TeamId.Value, out RoomTeamState? team))
            {
                team.ThemeBonusByRound[evt.GameRoundNumber] =
                    team.ThemeBonusByRound.GetValueOrDefault(evt.GameRoundNumber, 0) + evt.BonusPointsAwarded;
            }
            else if (state.PlayersBySessionId.TryGetValue(guess.PlayerSessionId, out RoomPlayerState? player))
            {
                player.ThemeBonusByRound[evt.GameRoundNumber] =
                    player.ThemeBonusByRound.GetValueOrDefault(evt.GameRoundNumber, 0) + evt.BonusPointsAwarded;
                player.TotalScore += evt.BonusPointsAwarded;
            }
        }

        if (evt.RaffleTicketsAwarded > 0 && evt.MintedTicketNumbers.Count > 0)
        {
            foreach (int ticketNumber in evt.MintedTicketNumbers)
            {
                if (state.Raffles.Tickets.Any(t => t.TicketNumber == ticketNumber))
                {
                    continue;
                }

                state.Raffles.Tickets.Add(new RaffleTicketEntry
                {
                    TicketNumber = ticketNumber,
                    PlayerSessionId = guess.PlayerSessionId,
                    PublicPlayerId = guess.PlayerId,
                    DisplayName = guess.DisplayName,
                    RuleKey = "theme_round_winner",
                    ReasonLabel = $"Theme Winner (R{evt.GameRoundNumber})",
                    GameRoundNumber = evt.GameRoundNumber,
                    SongNumber = guess.SongNumber,
                    TeamId = guess.TeamId,
                    Status = RaffleTicketStatus.Active
                });

                if (ticketNumber >= state.Raffles.NextTicketNumber)
                {
                    state.Raffles.NextTicketNumber = ticketNumber + 1;
                }
            }
        }
    }

    public static void ApplyWinnerUnselected(RoomRuntimeState state, ThemeWinnerUnselectedEvent evt)
    {
        ThemeGuessEntry? guess = state.Theme.FindGuess(evt.GuessId);
        if (guess is null || !guess.IsWinner)
        {
            return;
        }

        int bonusToReverse = guess.BonusPointsAwarded;
        if (bonusToReverse > 0)
        {
            if (state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams &&
                guess.TeamId.HasValue &&
                state.TeamsById.TryGetValue(guess.TeamId.Value, out RoomTeamState? team))
            {
                int nextTeamBonus = Math.Max(0, team.ThemeBonusByRound.GetValueOrDefault(evt.GameRoundNumber, 0) - bonusToReverse);
                if (nextTeamBonus == 0)
                {
                    team.ThemeBonusByRound.Remove(evt.GameRoundNumber);
                }
                else
                {
                    team.ThemeBonusByRound[evt.GameRoundNumber] = nextTeamBonus;
                }
            }
            else if (state.PlayersBySessionId.TryGetValue(guess.PlayerSessionId, out RoomPlayerState? player))
            {
                int nextBonus = Math.Max(0, player.ThemeBonusByRound.GetValueOrDefault(evt.GameRoundNumber, 0) - bonusToReverse);
                if (nextBonus == 0)
                {
                    player.ThemeBonusByRound.Remove(evt.GameRoundNumber);
                }
                else
                {
                    player.ThemeBonusByRound[evt.GameRoundNumber] = nextBonus;
                }

                player.TotalScore = Math.Max(0, player.TotalScore - bonusToReverse);
            }
        }

        if (guess.MintedTicketNumbers.Count > 0)
        {
            HashSet<int> removeNums = [.. guess.MintedTicketNumbers];
            state.Raffles.Tickets.RemoveAll(t => removeNums.Contains(t.TicketNumber));
            guess.MintedTicketNumbers.Clear();
        }

        guess.IsWinner = false;
        guess.BonusPointsAwarded = 0;
        guess.RaffleTicketsAwarded = 0;

        if (evt.ReopenGuesses && !state.Theme.HasAnyWinnerInRound(evt.GameRoundNumber))
        {
            state.Theme.GuessesClosedByRound.Remove(evt.GameRoundNumber);
        }
    }
}
