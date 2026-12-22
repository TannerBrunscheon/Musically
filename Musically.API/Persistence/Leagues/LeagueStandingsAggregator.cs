using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.API.Persistence.Leagues;

public sealed record LeagueStandingsMemberSource(
    Guid UserId,
    string DisplayName,
    LeagueTeamRole Role);

/// <summary>
/// Shared aggregator used by both Postgres and InMemory standings stores so sorting,
/// exhibition exclusion, and Regular badge evaluation stay 100% consistent.
/// </summary>
internal static class LeagueStandingsAggregator
{
    public static LeagueStandingsResponseDto Build(
        LeagueDetailDto league,
        IReadOnlyList<LeagueMatchResultFact> allFacts,
        IReadOnlyDictionary<Guid, IReadOnlyList<LeagueStandingsMemberSource>> activeMembersByTeam)
    {
        LeagueSettingsDto settings = league.Settings;
        LeagueEntityType targetEntityType = settings.CompetitionFormat == CompetitionFormat.Teams
            ? LeagueEntityType.Team
            : LeagueEntityType.Player;

        LeagueMatchResultFact[] relevantFacts = allFacts
            .Where(f => f.LeagueId == league.LeagueId && f.EntityType == targetEntityType && !f.IsVoided)
            .ToArray();

        int completedStandingsGames = relevantFacts
            .Where(f => f.CountsTowardStandings)
            .Select(f => f.RoomCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        IReadOnlyList<string> windowRoomCodes = RegularBadgeEvaluator.SelectWindowRoomCodes(
            relevantFacts.Select(f => (f.RoomCode, f.CountsTowardStandings, f.PlayedAtUtc)),
            settings);
        HashSet<string> windowSet = new(windowRoomCodes, StringComparer.OrdinalIgnoreCase);
        int windowCount = windowSet.Count;

        // Track which window matches each user participated in (for individual Regular badges)
        Dictionary<Guid, HashSet<string>> userWindowRooms = [];
        foreach (LeagueMatchResultFact fact in relevantFacts)
        {
            if (!windowSet.Contains(fact.RoomCode))
            {
                continue;
            }

            if (fact.EntityType == LeagueEntityType.Player)
            {
                AddUserRoom(userWindowRooms, fact.EntityId, fact.RoomCode);
            }

            foreach (Guid uid in fact.ParticipantUserIds)
            {
                AddUserRoom(userWindowRooms, uid, fact.RoomCode);
            }
        }

        LeagueMatchResultFact[] standingsFacts = relevantFacts
            .Where(f => f.CountsTowardStandings)
            .ToArray();

        Dictionary<Guid, HashSet<string>> entityWindowRooms = [];
        foreach (LeagueMatchResultFact fact in relevantFacts)
        {
            if (!windowSet.Contains(fact.RoomCode))
            {
                continue;
            }

            if (!entityWindowRooms.TryGetValue(fact.EntityId, out HashSet<string>? rooms))
            {
                rooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                entityWindowRooms[fact.EntityId] = rooms;
            }

            rooms.Add(fact.RoomCode);
        }

        var rawEntries = standingsFacts
            .GroupBy(f => f.EntityId)
            .Select(g =>
            {
                LeagueMatchResultFact latest = g.OrderByDescending(x => x.PlayedAtUtc).First();
                int gamesPlayed = g.Select(x => x.RoomCode).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                int wins = g.Count(x => x.FinalRank == 1);
                long totalPoints = g.Sum(x => (long)x.FinalPoints);
                int avgPoints = gamesPlayed > 0 ? (int)Math.Round(totalPoints / (double)gamesPlayed) : 0;

                int entityPlayedInWindow = entityWindowRooms.TryGetValue(g.Key, out HashSet<string>? eRooms)
                    ? eRooms.Count
                    : 0;
                RegularBadgeStatus badge = targetEntityType == LeagueEntityType.Player
                    ? RegularBadgeEvaluator.Evaluate(
                        settings,
                        windowCount,
                        userWindowRooms.TryGetValue(g.Key, out HashSet<string>? uRooms) ? uRooms.Count : 0)
                    : RegularBadgeEvaluator.Evaluate(settings, windowCount, entityPlayedInWindow);

                IReadOnlyList<LeagueStandingsMemberDto> members = [];
                if (targetEntityType == LeagueEntityType.Team &&
                    activeMembersByTeam.TryGetValue(g.Key, out IReadOnlyList<LeagueStandingsMemberSource>? sources))
                {
                    members = sources
                        .Select(m =>
                        {
                            int played = userWindowRooms.TryGetValue(m.UserId, out HashSet<string>? mRooms)
                                ? mRooms.Count
                                : 0;
                            RegularBadgeStatus mBadge = RegularBadgeEvaluator.Evaluate(settings, windowCount, played);
                            return new LeagueStandingsMemberDto(
                                m.UserId,
                                m.DisplayName,
                                m.Role,
                                mBadge.IsRegular,
                                mBadge.Label);
                        })
                        .ToArray();
                }

                return new
                {
                    EntityId = g.Key,
                    EntityType = targetEntityType,
                    latest.EntityName,
                    GamesPlayed = gamesPlayed,
                    Wins = wins,
                    TotalPoints = totalPoints,
                    AvgPoints = avgPoints,
                    Badge = badge,
                    IsSoloEntity = g.Any(x => x.IsSoloEntity),
                    ActiveMembers = members
                };
            })
            .OrderByDescending(e => e.TotalPoints)
            .ThenByDescending(e => e.Wins)
            .ThenBy(e => e.EntityName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        LeagueStandingsEntryDto[] entries = new LeagueStandingsEntryDto[rawEntries.Length];
        int currentRank = 0;
        long? prevPoints = null;
        for (int i = 0; i < rawEntries.Length; i++)
        {
            var e = rawEntries[i];
            if (prevPoints is null || e.TotalPoints != prevPoints.Value)
            {
                currentRank = i + 1;
                prevPoints = e.TotalPoints;
            }

            entries[i] = new LeagueStandingsEntryDto(
                EntityId: e.EntityId,
                EntityType: e.EntityType,
                EntityName: e.EntityName,
                Rank: currentRank,
                GamesPlayed: e.GamesPlayed,
                Wins: e.Wins,
                FirstPlaceFinishes: e.Wins,
                TotalPoints: e.TotalPoints,
                AveragePoints: e.AvgPoints,
                IsRegular: e.Badge.IsRegular,
                RegularLabel: e.Badge.Label,
                IsSoloEntity: e.IsSoloEntity,
                ActiveMembers: e.ActiveMembers);
        }

        return new LeagueStandingsResponseDto(
            LeagueId: league.LeagueId,
            CompetitionFormat: settings.CompetitionFormat,
            CompletedStandingsGames: completedStandingsGames,
            CompletedRegularWindowGames: windowCount,
            RegularsEnabled: settings.RegularsEnabled,
            RegularDisplayLabel: settings.RegularDisplayLabel,
            Entries: entries);
    }

    private static void AddUserRoom(Dictionary<Guid, HashSet<string>> map, Guid userId, string roomCode)
    {
        if (userId == Guid.Empty)
        {
            return;
        }

        if (!map.TryGetValue(userId, out HashSet<string>? rooms))
        {
            rooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            map[userId] = rooms;
        }

        rooms.Add(roomCode);
    }
}
