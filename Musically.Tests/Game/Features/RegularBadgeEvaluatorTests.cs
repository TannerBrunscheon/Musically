using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.Tests.Game.Features;

public sealed class RegularBadgeEvaluatorTests
{
    [Fact]
    public void Evaluate_FirstMatch_QualifiesAtDefault40Percent()
    {
        LeagueSettingsDto settings = LeagueSettingsDto.Default;
        RegularBadgeStatus status = RegularBadgeEvaluator.Evaluate(settings, completedLeagueGames: 1, playedCountInWindow: 1);

        Assert.True(status.IsRegular);
        Assert.Equal(1, status.GamesPlayedInWindow);
        Assert.Equal(1, status.WindowSize);
        Assert.Equal("Regular", status.Label);
    }

    [Fact]
    public void Evaluate_RespectsThreshold_AndCustomLabel()
    {
        LeagueSettingsDto settings = LeagueSettingsDto.Default with
        {
            RegularPercent = 40,
            RegularWindowSize = 10,
            RegularDisplayLabel = "VIP"
        };

        RegularBadgeStatus qualifies = RegularBadgeEvaluator.Evaluate(settings, completedLeagueGames: 10, playedCountInWindow: 4);
        Assert.True(qualifies.IsRegular);
        Assert.Equal("VIP", qualifies.Label);

        RegularBadgeStatus misses = RegularBadgeEvaluator.Evaluate(settings, completedLeagueGames: 10, playedCountInWindow: 3);
        Assert.False(misses.IsRegular);
        Assert.Null(misses.Label);
    }

    [Fact]
    public void Evaluate_DisabledOrZeroGames_NeverQualifies()
    {
        LeagueSettingsDto disabled = LeagueSettingsDto.Default with { RegularsEnabled = false };
        Assert.False(RegularBadgeEvaluator.Evaluate(disabled, 5, 5).IsRegular);
        Assert.False(RegularBadgeEvaluator.Evaluate(LeagueSettingsDto.Default, 0, 0).IsRegular);
    }

    [Fact]
    public void SelectWindowRoomCodes_RespectsExhibitionToggleAndWindowLimit()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var rows = new[]
        {
            ("R1", true, now.AddDays(-5)),
            ("R2", false, now.AddDays(-4)),
            ("R3", true, now.AddDays(-3)),
            ("R4", true, now.AddDays(-2)),
            ("R5", false, now.AddDays(-1))
        };

        LeagueSettingsDto withExh = LeagueSettingsDto.Default with
        {
            RegularWindowSize = 3,
            RegularCountExhibitionGames = true
        };
        IReadOnlyList<string> includeExh = RegularBadgeEvaluator.SelectWindowRoomCodes(rows, withExh);
        Assert.Equal(["R5", "R4", "R3"], includeExh);

        LeagueSettingsDto noExh = withExh with { RegularCountExhibitionGames = false };
        IReadOnlyList<string> excludeExh = RegularBadgeEvaluator.SelectWindowRoomCodes(rows, noExh);
        Assert.Equal(["R4", "R3", "R1"], excludeExh);
    }
}
