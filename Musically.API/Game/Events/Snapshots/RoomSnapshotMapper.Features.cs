using Musically.API.Game.Raffles;

namespace Musically.API.Game.Events;

public static partial class RoomSnapshotMapper
{
    private static RoomRaffleSnapshot CaptureRaffles(RoomRuntimeState state) =>
        new(
            [.. state.Raffles.Tickets],
            state.Raffles.NextTicketNumber,
            [.. state.Raffles.ExcludedPlayerIds],
            [.. state.Raffles.ExcludedTeamIds],
            [.. state.Raffles.MintedSongKeys],
            state.Raffles.ActiveDraw is { } draw
                ? new RaffleActiveDrawState
                {
                    DrawId = draw.DrawId,
                    Status = draw.Status,
                    WinningTicketNumber = draw.WinningTicketNumber,
                    EligibleTicketCount = draw.EligibleTicketCount,
                    EligiblePlayerCount = draw.EligiblePlayerCount,
                    SpinDurationMs = draw.SpinDurationMs,
                    SpinSeed = draw.SpinSeed,
                    StartedAtUtc = draw.StartedAtUtc
                }
                : null);

    private static RoomTeamSnapshot[] CaptureTeams(RoomRuntimeState state) =>
        state.TeamsById.Values
            .Select(t => new RoomTeamSnapshot(
                t.TeamId,
                t.Name,
                t.TeamCode,
                t.CreatedAtUtc,
                new Dictionary<string, int>(t.SongScoresByKey, StringComparer.Ordinal),
                new Dictionary<int, int>(t.RoundAdjustmentsByRound),
                new Dictionary<int, int>(t.RoundTotalsByRound),
                t.ThemeBonusByRound.Count > 0 ? new Dictionary<int, int>(t.ThemeBonusByRound) : null))
            .ToArray();

    private static RoomThemeSnapshot CaptureTheme(RoomRuntimeState state) =>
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

    private static void RestoreTeams(RoomRuntimeState state, RoomRuntimeSnapshot snapshot)
    {
        state.TeamsById.Clear();
        state.TeamIdByCode.Clear();
        if (snapshot.Teams is not { Length: > 0 })
        {
            return;
        }

        foreach (RoomTeamSnapshot t in snapshot.Teams)
        {
            RoomTeamState restoredTeam = new()
            {
                TeamId = t.TeamId,
                Name = t.Name,
                TeamCode = t.TeamCode,
                CreatedAtUtc = t.CreatedAtUtc
            };
            foreach ((string k, int v) in t.SongScoresByKey)
            {
                restoredTeam.SongScoresByKey[k] = v;
            }
            foreach ((int r, int v) in t.RoundAdjustmentsByRound)
            {
                restoredTeam.RoundAdjustmentsByRound[r] = v;
            }
            foreach ((int r, int v) in t.RoundTotalsByRound)
            {
                restoredTeam.RoundTotalsByRound[r] = v;
            }
            if (t.ThemeBonusByRound is { Count: > 0 })
            {
                foreach ((int r, int bonus) in t.ThemeBonusByRound)
                {
                    restoredTeam.ThemeBonusByRound[r] = bonus;
                }
            }
            state.TeamsById[restoredTeam.TeamId] = restoredTeam;
            state.TeamIdByCode[restoredTeam.TeamCode] = restoredTeam.TeamId;
        }
    }

    private static void RestoreTheme(RoomRuntimeState state, RoomRuntimeSnapshot snapshot)
    {
        state.Theme.Guesses.Clear();
        state.Theme.GuessesClosedByRound.Clear();
        if (snapshot.Theme is not { } themeSnap)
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

    private static void RestoreRaffles(RoomRuntimeState state, RoomRuntimeSnapshot snapshot)
    {
        if (snapshot.Raffles is not { } raffleSnap)
        {
            return;
        }

        state.Raffles.Tickets.Clear();
        state.Raffles.Tickets.AddRange(raffleSnap.Tickets);
        state.Raffles.NextTicketNumber = Math.Max(1, raffleSnap.NextTicketNumber);
        state.Raffles.ExcludedPlayerIds.Clear();
        foreach (Guid pid in raffleSnap.ExcludedPlayerIds)
        {
            state.Raffles.ExcludedPlayerIds.Add(pid);
        }
        state.Raffles.ExcludedTeamIds.Clear();
        foreach (Guid tid in raffleSnap.ExcludedTeamIds)
        {
            state.Raffles.ExcludedTeamIds.Add(tid);
        }
        state.Raffles.MintedSongKeys.Clear();
        foreach (string key in raffleSnap.MintedSongKeys)
        {
            state.Raffles.MintedSongKeys.Add(key);
        }
        state.Raffles.ActiveDraw = raffleSnap.ActiveDraw;
    }
}
