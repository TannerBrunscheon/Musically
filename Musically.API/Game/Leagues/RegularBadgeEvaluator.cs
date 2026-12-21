using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Leagues;

/// <summary>
/// Evaluated Regular badge status for a League entity or individual player (#67).
/// </summary>
[EngineLayer(EngineTier.Feature, "Evaluated Regular badge qualification result")]
public sealed record RegularBadgeStatus(
    bool IsRegular,
    int GamesPlayedInWindow,
    int WindowSize,
    string? Label);

/// <summary>
/// [Layer 2] Pure attendance evaluator for Weekly League "Regular" badges (#67).
/// Formula: playedCount * 100 >= regularPercent * Math.Min(completedLeagueGames, regularWindowSize).
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Weekly League Regular badge evaluator")]
public static class RegularBadgeEvaluator
{
    public static RegularBadgeStatus Evaluate(
        LeagueSettingsDto settings,
        int completedLeagueGames,
        int playedCountInWindow)
    {
        if (!settings.RegularsEnabled || completedLeagueGames <= 0)
        {
            return new RegularBadgeStatus(
                IsRegular: false,
                GamesPlayedInWindow: Math.Max(0, playedCountInWindow),
                WindowSize: 0,
                Label: null);
        }

        int normalizedWindowSize = Math.Clamp(
            settings.RegularWindowSize,
            LeagueSettingsNormalizer.MinRegularWindowSize,
            LeagueSettingsNormalizer.MaxRegularWindowSize);
        int normalizedPercent = Math.Clamp(
            settings.RegularPercent,
            LeagueSettingsNormalizer.MinRegularPercent,
            LeagueSettingsNormalizer.MaxRegularPercent);

        int window = Math.Min(completedLeagueGames, normalizedWindowSize);
        int clampedPlayed = Math.Clamp(playedCountInWindow, 0, window);
        bool qualifies = clampedPlayed * 100 >= normalizedPercent * window;
        string label = string.IsNullOrWhiteSpace(settings.RegularDisplayLabel)
            ? "Regular"
            : settings.RegularDisplayLabel.Trim();

        return new RegularBadgeStatus(
            IsRegular: qualifies,
            GamesPlayedInWindow: clampedPlayed,
            WindowSize: window,
            Label: qualifies ? label : null);
    }

    public static IReadOnlyList<string> SelectWindowRoomCodes(
        IEnumerable<(string RoomCode, bool CountsTowardStandings, DateTimeOffset PlayedAtUtc)> matchRows,
        LeagueSettingsDto settings)
    {
        int windowSize = Math.Clamp(
            settings.RegularWindowSize,
            LeagueSettingsNormalizer.MinRegularWindowSize,
            LeagueSettingsNormalizer.MaxRegularWindowSize);

        return matchRows
            .Where(m => settings.RegularCountExhibitionGames || m.CountsTowardStandings)
            .GroupBy(m => m.RoomCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => (RoomCode: g.Key, PlayedAtUtc: g.Max(x => x.PlayedAtUtc)))
            .OrderByDescending(m => m.PlayedAtUtc)
            .Take(windowSize)
            .Select(m => m.RoomCode)
            .ToArray();
    }
}
