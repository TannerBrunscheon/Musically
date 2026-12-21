using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.Tests.Game;

public sealed class LeagueSettingsNormalizerTests
{
    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndDefaultsLabels()
    {
        LeagueSettingsDto raw = new(
            CompetitionFormat: (CompetitionFormat)99,
            TeamRosterPolicy: (TeamRosterPolicy)99,
            RosterTransferPolicy: (RosterTransferPolicy)99,
            MaxTeamSize: 100,
            LeagueAutoEnroll: true,
            AllowWalkInTeams: true,
            AllowSoloInTeamLeague: false,
            AllowSubs: true,
            RequireRegisteredAccount: true,
            RegularsEnabled: true,
            RegularPercent: 0,
            RegularWindowSize: 999,
            RegularCountExhibitionGames: false,
            RegularDisplayLabel: "   ",
            ShowRegularOnStage: false);

        LeagueSettingsDto normalized = LeagueSettingsNormalizer.Normalize(raw);

        Assert.Equal(CompetitionFormat.Solo, normalized.CompetitionFormat);
        Assert.Equal(TeamRosterPolicy.CaptainsAndPlayers, normalized.TeamRosterPolicy);
        Assert.Equal(RosterTransferPolicy.Open, normalized.RosterTransferPolicy);
        Assert.Equal(LeagueSettingsNormalizer.MaxAllowedTeamSize, normalized.MaxTeamSize);
        Assert.Equal(LeagueSettingsNormalizer.MinRegularPercent, normalized.RegularPercent);
        Assert.Equal(LeagueSettingsNormalizer.MaxRegularWindowSize, normalized.RegularWindowSize);
        Assert.Equal("Regular", normalized.RegularDisplayLabel);
        Assert.False(normalized.AllowSoloInTeamLeague);
        Assert.False(normalized.RegularCountExhibitionGames);
        Assert.False(normalized.ShowRegularOnStage);
    }

    [Fact]
    public void Normalize_NullInput_ReturnsDefaults()
    {
        LeagueSettingsDto normalized = LeagueSettingsNormalizer.Normalize(null);

        Assert.True(normalized.LeagueAutoEnroll);
        Assert.True(normalized.RegularsEnabled);
        Assert.Equal(40, normalized.RegularPercent);
        Assert.Equal(10, normalized.RegularWindowSize);
        Assert.Equal("Regular", normalized.RegularDisplayLabel);
    }

    [Theory]
    [InlineData(null, "Taproom Tuesday Trivia!", "taproom-tuesday-trivia")]
    [InlineData("  My__Custom--Slug  ", "Ignored Name", "my-custom-slug")]
    [InlineData("!!!", "???", "league")]
    public void NormalizeSlug_ProducesUrlSafeSlug(string? requested, string fallback, string expected) =>
        Assert.Equal(expected, LeagueSettingsNormalizer.NormalizeSlug(requested, fallback));
}
