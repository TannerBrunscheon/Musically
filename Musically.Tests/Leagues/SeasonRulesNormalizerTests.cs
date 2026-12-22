using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.Tests.Leagues;

public sealed class SeasonRulesNormalizerTests
{
    [Fact]
    public void Normalize_Null_ReturnsSensibleDefaults()
    {
        SeasonRulesDto normalized = SeasonRulesNormalizer.Normalize(null);

        Assert.Equal(SeasonScoringMode.Cumulative, normalized.ScoringMode);
        Assert.Equal(SeasonRosterCarryOver.CarryOver, normalized.DefaultRosterCarryOver);
        Assert.Equal(0, normalized.DropLowestWeeks);
        Assert.Equal(0, normalized.BeyondTablePoints);
        Assert.Equal(SeasonRulesDto.DefaultPlacementPoints, normalized.PlacementPoints);
        Assert.Equal(SeasonRulesDto.DefaultTiebreakers, normalized.Tiebreakers);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndDeduplicatesTiebreakers()
    {
        SeasonRulesDto input = new(
            ScoringMode: SeasonScoringMode.NightlyPlacementPoints,
            PlacementPoints: [5000, -5, 10],
            BeyondTablePoints: -10,
            DropLowestWeeks: 99,
            Tiebreakers: [SeasonTiebreaker.AverageScore, SeasonTiebreaker.AverageScore, SeasonTiebreaker.MatchWins],
            DefaultRosterCarryOver: SeasonRosterCarryOver.FreshRegistration);

        SeasonRulesDto result = SeasonRulesNormalizer.Normalize(input);

        Assert.Equal(SeasonScoringMode.NightlyPlacementPoints, result.ScoringMode);
        Assert.Equal([1000, 0, 10], result.PlacementPoints);
        Assert.Equal(0, result.BeyondTablePoints);
        Assert.Equal(SeasonRulesNormalizer.MaxDropLowestWeeks, result.DropLowestWeeks);
        Assert.Equal([SeasonTiebreaker.AverageScore, SeasonTiebreaker.MatchWins], result.Tiebreakers);
        Assert.Equal(SeasonRosterCarryOver.FreshRegistration, result.DefaultRosterCarryOver);
    }

    [Fact]
    public void NormalizeName_FallsBackToSeasonNumberAndTrimsLength()
    {
        Assert.Equal("Season 3", SeasonRulesNormalizer.NormalizeName("   ", 3));
        string longName = new('A', 100);
        Assert.Equal(SeasonRulesNormalizer.MaxSeasonNameLength, SeasonRulesNormalizer.NormalizeName(longName, 1).Length);
    }
}
