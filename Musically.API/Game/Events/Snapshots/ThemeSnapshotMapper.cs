using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Snapshot capture and restore helper for <see cref="RoomThemeState"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Theme snapshot mapper")]
public static class ThemeSnapshotMapper
{
    public static RoomThemeSnapshot Capture(RoomRuntimeState state) =>
        new(
            state.Theme.Guesses.Select(g => new RoomThemeGuessSnapshot(
                g.GuessId,
                g.GameRoundNumber,
                g.SongNumber,
                g.PlayerSessionId,
                g.PlayerId,
                g.DisplayName,
                g.TeamId,
                g.TeamName,
                g.GuessText,
                g.SubmittedAtUtc,
                g.IsWinner,
                g.BonusPointsAwarded,
                g.RaffleTicketsAwarded,
                [.. g.MintedTicketNumbers])).ToArray(),
            new Dictionary<int, bool>(state.Theme.GuessesClosedByRound));

    public static void Restore(RoomRuntimeState state, RoomThemeSnapshot? themeSnap)
    {
        state.Theme.Guesses.Clear();
        state.Theme.GuessesClosedByRound.Clear();
        if (themeSnap is null)
        {
            return;
        }

        foreach (RoomThemeGuessSnapshot g in themeSnap.Guesses)
        {
            ThemeGuessEntry entry = new()
            {
                GuessId = g.GuessId,
                GameRoundNumber = g.GameRoundNumber,
                SongNumber = g.SongNumber,
                PlayerSessionId = g.PlayerSessionId,
                PlayerId = g.PlayerId,
                DisplayName = g.DisplayName,
                TeamId = g.TeamId,
                TeamName = g.TeamName,
                GuessText = g.GuessText,
                SubmittedAtUtc = g.SubmittedAtUtc,
                IsWinner = g.IsWinner,
                BonusPointsAwarded = g.BonusPointsAwarded,
                RaffleTicketsAwarded = g.RaffleTicketsAwarded
            };
            if (g.MintedTicketNumbers is { Length: > 0 })
            {
                entry.MintedTicketNumbers.AddRange(g.MintedTicketNumbers);
            }
            state.Theme.Guesses.Add(entry);
        }
        foreach ((int r, bool closed) in themeSnap.GuessesClosedByRound)
        {
            state.Theme.GuessesClosedByRound[r] = closed;
        }
    }
}
