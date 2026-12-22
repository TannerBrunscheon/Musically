using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Leagues;

/// <summary>
/// [Layer 2] Input row for pure Season Standings calculation (#122).
/// </summary>
[EngineLayer(EngineTier.Feature, "Season match input record")]
public sealed record SeasonMatchResultInput(
    string RoomCode,
    bool CountsTowardStandings,
    bool IsVoided,
    LeagueEntityType EntityType,
    Guid EntityId,
    string EntityName,
    int FinalPoints,
    int FinalRank,
    DateTimeOffset PlayedAtUtc,
    IReadOnlyList<Guid> ParticipantUserIds,
    bool IsSoloEntity = false);

/// <summary>
/// [Layer 2] Member metadata fed into Season Standings output (#122).
/// </summary>
[EngineLayer(EngineTier.Feature, "Season member metadata record")]
public sealed record SeasonMemberInfo(
    Guid UserId,
    string DisplayName,
    LeagueTeamRole Role);

/// <summary>
/// [Layer 2] Pure deterministic Season Standings calculator supporting Cumulative vs
/// NightlyPlacementPoints (competition ranking 1,1,3), DropLowestWeeks (missed weeks = 0),
/// and ordered tiebreakers with co-leader rank sharing (#122).
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Season Standings calculator")]
public static class SeasonStandingsCalculator
{
    public static SeasonStandingsResponseDto Calculate(
        Guid seasonId,
        Guid leagueId,
        int seasonNumber,
        string seasonName,
        SeasonStatus status,
        LeagueSettingsDto leagueSettings,
        SeasonRulesDto rawRules,
        bool rulesLocked,
        IReadOnlyList<SeasonMatchResultInput> seasonFacts,
        IReadOnlyDictionary<Guid, IReadOnlyList<SeasonMemberInfo>> membersByTeam,
        IReadOnlyCollection<string> regularWindowRoomCodes,
        IReadOnlyDictionary<Guid, int> userRegularPlayedCounts,
        IReadOnlyDictionary<Guid, int> entityRegularPlayedCounts)
    {
        SeasonRulesDto rules = SeasonRulesNormalizer.Normalize(rawRules);
        LeagueEntityType targetEntityType = leagueSettings.CompetitionFormat == CompetitionFormat.Teams
            ? LeagueEntityType.Team
            : LeagueEntityType.Player;

        SeasonMatchResultInput[] countedFacts = seasonFacts
            .Where(f => f.EntityType == targetEntityType && f.CountsTowardStandings && !f.IsVoided)
            .ToArray();

        string[] countedRooms = countedFacts
            .Select(f => f.RoomCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        int totalCountedMatches = countedRooms.Length;
        int keepCount = rules.DropLowestWeeks > 0 && totalCountedMatches > rules.DropLowestWeeks
            ? Math.Max(1, totalCountedMatches - rules.DropLowestWeeks)
            : totalCountedMatches;

        int windowCount = regularWindowRoomCodes.Count;

        // Compute per-match scores (raw or competition-ranked placement points)
        Dictionary<Guid, List<int>> entityMatchScores = [];
        Dictionary<Guid, int> entityWins = [];
        Dictionary<Guid, int> entityGamesPlayed = [];
        Dictionary<Guid, long> entityRawTotal = [];
        Dictionary<Guid, string> entityLatestName = [];
        Dictionary<Guid, DateTimeOffset> entityLatestPlayed = [];
        Dictionary<Guid, bool> entitySolo = [];

        foreach (IGrouping<string, SeasonMatchResultInput> matchGroup in countedFacts.GroupBy(f => f.RoomCode, StringComparer.OrdinalIgnoreCase))
        {
            SeasonMatchResultInput[] ordered = matchGroup
                .OrderByDescending(f => f.FinalPoints)
                .ThenBy(f => f.FinalRank <= 0 ? int.MaxValue : f.FinalRank)
                .ToArray();

            int currentNightRank = 0;
            int? prevNightPoints = null;
            for (int i = 0; i < ordered.Length; i++)
            {
                SeasonMatchResultInput f = ordered[i];
                if (prevNightPoints is null || f.FinalPoints != prevNightPoints.Value)
                {
                    currentNightRank = i + 1;
                    prevNightPoints = f.FinalPoints;
                }

                int matchScore = rules.ScoringMode == SeasonScoringMode.NightlyPlacementPoints
                    ? ResolvePlacementPoints(rules, currentNightRank)
                    : f.FinalPoints;

                if (!entityMatchScores.TryGetValue(f.EntityId, out List<int>? scores))
                {
                    scores = [];
                    entityMatchScores[f.EntityId] = scores;
                }
                scores.Add(matchScore);

                entityGamesPlayed[f.EntityId] = entityGamesPlayed.GetValueOrDefault(f.EntityId) + 1;
                entityRawTotal[f.EntityId] = entityRawTotal.GetValueOrDefault(f.EntityId) + f.FinalPoints;
                if (currentNightRank == 1)
                {
                    entityWins[f.EntityId] = entityWins.GetValueOrDefault(f.EntityId) + 1;
                }

                if (!entityLatestPlayed.TryGetValue(f.EntityId, out DateTimeOffset lastDt) || f.PlayedAtUtc >= lastDt)
                {
                    entityLatestPlayed[f.EntityId] = f.PlayedAtUtc;
                    entityLatestName[f.EntityId] = f.EntityName;
                }

                if (f.IsSoloEntity)
                {
                    entitySolo[f.EntityId] = true;
                }
            }
        }

        List<ComputedEntry> computed = [];
        foreach ((Guid entityId, List<int> playedScores) in entityMatchScores)
        {
            int gamesPlayed = entityGamesPlayed[entityId];
            int wins = entityWins.GetValueOrDefault(entityId);
            long rawTotal = entityRawTotal[entityId];
            int highestSingle = playedScores.Count > 0 ? playedScores.Max() : 0;

            long seasonPoints;
            int droppedCount;
            if (rules.DropLowestWeeks > 0 && totalCountedMatches > rules.DropLowestWeeks)
            {
                // Pad missed counted weeks with 0 so missed weeks drop first.
                int missedWeeks = Math.Max(0, totalCountedMatches - playedScores.Count);
                List<int> allWeekScores = new(totalCountedMatches);
                allWeekScores.AddRange(playedScores);
                for (int m = 0; m < missedWeeks; m++)
                {
                    allWeekScores.Add(0);
                }

                seasonPoints = allWeekScores
                    .OrderByDescending(s => s)
                    .Take(keepCount)
                    .Sum(s => (long)s);
                droppedCount = totalCountedMatches - keepCount;
            }
            else
            {
                seasonPoints = playedScores.Sum(s => (long)s);
                droppedCount = 0;
            }

            int averagePoints = gamesPlayed > 0
                ? (int)Math.Round(playedScores.Sum(s => (long)s) / (double)gamesPlayed)
                : 0;

            int regPlayed = targetEntityType == LeagueEntityType.Player
                ? userRegularPlayedCounts.GetValueOrDefault(entityId)
                : entityRegularPlayedCounts.GetValueOrDefault(entityId);
            RegularBadgeStatus badge = RegularBadgeEvaluator.Evaluate(leagueSettings, windowCount, regPlayed);

            IReadOnlyList<LeagueStandingsMemberDto> activeMembers = [];
            if (targetEntityType == LeagueEntityType.Team &&
                membersByTeam.TryGetValue(entityId, out IReadOnlyList<SeasonMemberInfo>? teamMembers))
            {
                activeMembers = teamMembers
                    .Select(m =>
                    {
                        RegularBadgeStatus mBadge = RegularBadgeEvaluator.Evaluate(
                            leagueSettings,
                            windowCount,
                            userRegularPlayedCounts.GetValueOrDefault(m.UserId));
                        return new LeagueStandingsMemberDto(m.UserId, m.DisplayName, m.Role, mBadge.IsRegular, mBadge.Label);
                    })
                    .ToArray();
            }

            computed.Add(new ComputedEntry(
                entityId,
                targetEntityType,
                entityLatestName[entityId],
                gamesPlayed,
                wins,
                rawTotal,
                seasonPoints,
                highestSingle,
                averagePoints,
                droppedCount,
                badge.IsRegular,
                badge.Label,
                entitySolo.GetValueOrDefault(entityId),
                activeMembers));
        }

        IReadOnlyList<SeasonTiebreaker> tiebreakers = rules.Tiebreakers ?? SeasonRulesDto.DefaultTiebreakers;
        computed.Sort((a, b) =>
        {
            int cmp = b.SeasonPoints.CompareTo(a.SeasonPoints);
            if (cmp != 0)
            {
                return cmp;
            }

            foreach (SeasonTiebreaker tb in tiebreakers)
            {
                cmp = CompareTiebreaker(a, b, tb);
                if (cmp != 0)
                {
                    return cmp;
                }
            }

            return StringComparer.OrdinalIgnoreCase.Compare(a.EntityName, b.EntityName);
        });

        SeasonStandingsEntryDto[] entries = new SeasonStandingsEntryDto[computed.Count];
        int rank = 0;
        ComputedEntry? prev = null;
        for (int i = 0; i < computed.Count; i++)
        {
            ComputedEntry cur = computed[i];
            if (prev is null || !AreTiedOnPointsAndTiebreakers(prev, cur, tiebreakers))
            {
                rank = i + 1;
                prev = cur;
            }

            entries[i] = new SeasonStandingsEntryDto(
                cur.EntityId,
                cur.EntityType,
                cur.EntityName,
                rank,
                cur.GamesPlayed,
                cur.Wins,
                cur.RawTotalPoints,
                cur.SeasonPoints,
                cur.HighestSingleMatchScore,
                cur.AveragePoints,
                cur.DroppedMatchesCount,
                cur.IsRegular,
                cur.RegularLabel,
                cur.IsSoloEntity,
                cur.ActiveMembers);
        }

        return new SeasonStandingsResponseDto(
            seasonId,
            leagueId,
            seasonNumber,
            seasonName,
            status,
            leagueSettings.CompetitionFormat,
            rules,
            rulesLocked,
            totalCountedMatches,
            keepCount,
            windowCount,
            leagueSettings.RegularsEnabled,
            leagueSettings.RegularDisplayLabel,
            entries);
    }

    private static int ResolvePlacementPoints(SeasonRulesDto rules, int rank)
    {
        IReadOnlyList<int> table = rules.PlacementPoints ?? SeasonRulesDto.DefaultPlacementPoints;
        return rank >= 1 && rank <= table.Count
            ? table[rank - 1]
            : rules.BeyondTablePoints;
    }

    private static int CompareTiebreaker(ComputedEntry a, ComputedEntry b, SeasonTiebreaker tb) =>
        tb switch
        {
            SeasonTiebreaker.MatchWins => b.Wins.CompareTo(a.Wins),
            SeasonTiebreaker.HighestSingleMatchScore => b.HighestSingleMatchScore.CompareTo(a.HighestSingleMatchScore),
            SeasonTiebreaker.AverageScore => b.AveragePoints.CompareTo(a.AveragePoints),
            _ => 0
        };

    private static bool AreTiedOnPointsAndTiebreakers(
        ComputedEntry a,
        ComputedEntry b,
        IReadOnlyList<SeasonTiebreaker> tiebreakers)
    {
        if (a.SeasonPoints != b.SeasonPoints)
        {
            return false;
        }

        foreach (SeasonTiebreaker tb in tiebreakers)
        {
            if (CompareTiebreaker(a, b, tb) != 0)
            {
                return false;
            }
        }

        return true;
    }

    private sealed record ComputedEntry(
        Guid EntityId,
        LeagueEntityType EntityType,
        string EntityName,
        int GamesPlayed,
        int Wins,
        long RawTotalPoints,
        long SeasonPoints,
        int HighestSingleMatchScore,
        int AveragePoints,
        int DroppedMatchesCount,
        bool IsRegular,
        string? RegularLabel,
        bool IsSoloEntity,
        IReadOnlyList<LeagueStandingsMemberDto> ActiveMembers);
}
