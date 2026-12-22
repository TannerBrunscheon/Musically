using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.Tests.Leagues;

public sealed class SeasonStandingsCalculatorTests
{
    private static readonly Guid SeasonId = Guid.NewGuid();
    private static readonly Guid LeagueId = Guid.NewGuid();
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Cumulative_ExcludesVoidedAndExhibitionMatches()
    {
        Guid alpha = Guid.NewGuid();
        Guid beta = Guid.NewGuid();
        LeagueSettingsDto settings = new(CompetitionFormat: CompetitionFormat.Solo, RegularsEnabled: false);

        SeasonMatchResultInput[] facts =
        [
            new("M1", true, false, LeagueEntityType.Player, alpha, "Alpha", 1000, 1, BaseTime, [alpha]),
            new("M1", true, false, LeagueEntityType.Player, beta, "Beta", 800, 2, BaseTime, [beta]),
            new("M2", false, false, LeagueEntityType.Player, beta, "Beta", 5000, 1, BaseTime.AddDays(7), [beta]), // exhibition
            new("M3", true, true, LeagueEntityType.Player, beta, "Beta", 9000, 1, BaseTime.AddDays(14), [beta]), // voided
        ];

        SeasonStandingsResponseDto res = SeasonStandingsCalculator.Calculate(
            SeasonId, LeagueId, 1, "Fall 2026", SeasonStatus.Active,
            settings, SeasonRulesDto.Default, true, facts,
            new Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>>(),
            [], new Dictionary<Guid, int>(), new Dictionary<Guid, int>());

        Assert.Equal(1, res.CompletedCountedMatches);
        Assert.Equal(2, res.Entries.Count);
        Assert.Equal("Alpha", res.Entries[0].EntityName);
        Assert.Equal(1000, res.Entries[0].SeasonPoints);
        Assert.Equal(1, res.Entries[0].Rank);
        Assert.Equal("Beta", res.Entries[1].EntityName);
        Assert.Equal(800, res.Entries[1].SeasonPoints);
    }

    [Fact]
    public void NightlyPlacementPoints_TiesUseCompetitionRankingFullPoints()
    {
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        Guid c = Guid.NewGuid();
        LeagueSettingsDto settings = new(CompetitionFormat: CompetitionFormat.Solo, RegularsEnabled: false);
        SeasonRulesDto rules = new(
            ScoringMode: SeasonScoringMode.NightlyPlacementPoints,
            PlacementPoints: [10, 7, 5, 3],
            BeyondTablePoints: 1);

        // Night 1: A and B tie for 1st (both earn 10); C is 3rd (earns 5, skipping 7)
        SeasonMatchResultInput[] facts =
        [
            new("N1", true, false, LeagueEntityType.Player, a, "A", 1200, 1, BaseTime, [a]),
            new("N1", true, false, LeagueEntityType.Player, b, "B", 1200, 1, BaseTime, [b]),
            new("N1", true, false, LeagueEntityType.Player, c, "C", 900, 3, BaseTime, [c]),
        ];

        SeasonStandingsResponseDto res = SeasonStandingsCalculator.Calculate(
            SeasonId, LeagueId, 1, "Winter", SeasonStatus.Active,
            settings, rules, true, facts,
            new Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>>(),
            [], new Dictionary<Guid, int>(), new Dictionary<Guid, int>());

        Assert.Equal(10, res.Entries.Single(e => e.EntityName == "A").SeasonPoints);
        Assert.Equal(1, res.Entries.Single(e => e.EntityName == "A").Rank);
        Assert.Equal(10, res.Entries.Single(e => e.EntityName == "B").SeasonPoints);
        Assert.Equal(1, res.Entries.Single(e => e.EntityName == "B").Rank); // co-leaders!
        Assert.Equal(5, res.Entries.Single(e => e.EntityName == "C").SeasonPoints);
        Assert.Equal(3, res.Entries.Single(e => e.EntityName == "C").Rank);
    }

    [Fact]
    public void DropLowestWeeks_DropsMissedWeeksFirstAndGuardsSmallSample()
    {
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        LeagueSettingsDto settings = new(CompetitionFormat: CompetitionFormat.Solo, RegularsEnabled: false);
        SeasonRulesDto rules = new(ScoringMode: SeasonScoringMode.Cumulative, DropLowestWeeks: 1);

        // 3 counted weeks total -> keep best 2
        SeasonMatchResultInput[] facts =
        [
            new("W1", true, false, LeagueEntityType.Player, a, "A", 1000, 1, BaseTime, [a]),
            new("W2", true, false, LeagueEntityType.Player, a, "A", 900, 1, BaseTime.AddDays(7), [a]),
            new("W3", true, false, LeagueEntityType.Player, a, "A", 200, 2, BaseTime.AddDays(14), [a]), // dropped
            new("W1", true, false, LeagueEntityType.Player, b, "B", 800, 2, BaseTime, [b]),
            new("W3", true, false, LeagueEntityType.Player, b, "B", 700, 1, BaseTime.AddDays(14), [b]),
            // B missed W2 (0 pts) -> W2 is dropped, keeps 800 + 700 = 1500
        ];

        SeasonStandingsResponseDto res = SeasonStandingsCalculator.Calculate(
            SeasonId, LeagueId, 1, "Spring", SeasonStatus.Active,
            settings, rules, true, facts,
            new Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>>(),
            [], new Dictionary<Guid, int>(), new Dictionary<Guid, int>());

        Assert.Equal(2, res.KeptMatchesCount);
        Assert.Equal(1900, res.Entries.Single(e => e.EntityName == "A").SeasonPoints);
        Assert.Equal(1, res.Entries.Single(e => e.EntityName == "A").DroppedMatchesCount);
        Assert.Equal(1500, res.Entries.Single(e => e.EntityName == "B").SeasonPoints);
        Assert.Equal(1, res.Entries.Single(e => e.EntityName == "B").DroppedMatchesCount);
    }

    [Fact]
    public void Tiebreakers_ApplyConfiguredOrder()
    {
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        LeagueSettingsDto settings = new(CompetitionFormat: CompetitionFormat.Solo, RegularsEnabled: false);
        SeasonRulesDto rules = new(
            ScoringMode: SeasonScoringMode.Cumulative,
            Tiebreakers: [SeasonTiebreaker.HighestSingleMatchScore, SeasonTiebreaker.MatchWins]);

        // Both have 1000 total pts: A has 1 match (1000), B has 2 matches (500 + 500)
        SeasonMatchResultInput[] facts =
        [
            new("W1", true, false, LeagueEntityType.Player, a, "A", 1000, 1, BaseTime, [a]),
            new("W1", true, false, LeagueEntityType.Player, b, "B", 500, 2, BaseTime, [b]),
            new("W2", true, false, LeagueEntityType.Player, b, "B", 500, 1, BaseTime.AddDays(7), [b]),
        ];

        SeasonStandingsResponseDto res = SeasonStandingsCalculator.Calculate(
            SeasonId, LeagueId, 1, "Summer", SeasonStatus.Active,
            settings, rules, true, facts,
            new Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>>(),
            [], new Dictionary<Guid, int>(), new Dictionary<Guid, int>());

        Assert.Equal("A", res.Entries[0].EntityName);
        Assert.Equal(1, res.Entries[0].Rank);
        Assert.Equal("B", res.Entries[1].EntityName);
        Assert.Equal(2, res.Entries[1].Rank);
    }
}
