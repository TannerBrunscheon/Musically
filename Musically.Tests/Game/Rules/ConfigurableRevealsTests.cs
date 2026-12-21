using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.Tests.Game;

public sealed class ConfigurableRevealsTests
{
    [Fact]
    public void MaxRevealPercentZero_ProducesAudioOnlyWithNoRevealSteps()
    {
        RevealRulesDto rules = new(MaxRevealPercent: 0);
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Hello World", "Sample Artist", 60000, new Random(7), rules);
        Assert.Empty(schedule.Steps);
    }

    [Fact]
    public void ShortTrackClamping_AlwaysPreservesMonotonicBounds()
    {
        RevealRulesDto rules = new(InitialSilenceSeconds: 20, FinalRevealBufferSeconds: 15);
        (int start, int weightedEnd, int rapidEnd) = RevealScheduleBuilder.ComputeTimelineBounds(10000, rules);
        Assert.InRange(start, 0, 10000);
        Assert.InRange(weightedEnd, start, rapidEnd);
        Assert.InRange(rapidEnd, weightedEnd, 10000);

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Short Track", "Artist", 10000, new Random(1), rules);
        Assert.All(schedule.Steps, s => Assert.InRange(s.AtMs, 0, 10000));
    }

    [Fact]
    public void InitialSilenceZero_RevealsFirstStepAtZeroMs()
    {
        RevealRulesDto rules = new(InitialSilenceSeconds: 0, FinalRevealBufferSeconds: 4);
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Instant Song", "Artist", 60000, new Random(3), rules);
        Assert.NotEmpty(schedule.Steps);
        Assert.Equal(0, schedule.Steps[0].AtMs);
    }

    [Fact]
    public void RevealTargetMode_TitleOnlyAndArtistOnly_RestrictSteps()
    {
        CombinedRevealSchedule titleOnly = RevealScheduleBuilder.BuildCombined(
            "Title One", "Artist One", 60000, new Random(2), new RevealRulesDto(RevealTargetMode: RevealTargetMode.TitleOnly));
        Assert.NotEmpty(titleOnly.Steps);
        Assert.All(titleOnly.Steps, s => Assert.Equal(RevealTarget.Title, s.Target));

        CombinedRevealSchedule artistOnly = RevealScheduleBuilder.BuildCombined(
            "Title One", "Artist One", 60000, new Random(2), new RevealRulesDto(RevealTargetMode: RevealTargetMode.ArtistOnly));
        Assert.NotEmpty(artistOnly.Steps);
        Assert.All(artistOnly.Steps, s => Assert.Equal(RevealTarget.Artist, s.Target));
    }

    [Fact]
    public void ShowWordStructure_AppliesSpacesWordLengthsAndHiddenBoundaries()
    {
        CombinedRevealSchedule withPunct = RevealScheduleBuilder.BuildCombined(
            "Don't Stop!", "Band", 60000, new Random(1), new RevealRulesDto(ShowWordStructure: ShowWordStructure.SpacesAndPunctuation));
        Assert.Equal("___'_ ____!", withPunct.InitialTitleMask);

        CombinedRevealSchedule wordLengths = RevealScheduleBuilder.BuildCombined(
            "Don't Stop!", "Band", 60000, new Random(1), new RevealRulesDto(ShowWordStructure: ShowWordStructure.WordLengthsOnly));
        Assert.Equal("_____ _____", wordLengths.InitialTitleMask);

        CombinedRevealSchedule hidden = RevealScheduleBuilder.BuildCombined(
            "Don't Stop!", "Band", 60000, new Random(1), new RevealRulesDto(ShowWordStructure: ShowWordStructure.HiddenBoundaries));
        Assert.Equal("________", hidden.InitialTitleMask);
    }

    [Theory]
    [InlineData(RevealOrder.RareFirst)]
    [InlineData(RevealOrder.CommonFirst)]
    [InlineData(RevealOrder.Random)]
    [InlineData(RevealOrder.WordStartsFirst)]
    [InlineData(RevealOrder.LeftToRight)]
    public void AllRevealOrders_AreDeterministicFromSeed(RevealOrder order)
    {
        RevealRulesDto rules = new(RevealOrder: order);
        CombinedRevealSchedule a = RevealScheduleBuilder.BuildCombined("Quiet Storm", "Velvet Echo", 60000, new Random(99), rules);
        CombinedRevealSchedule b = RevealScheduleBuilder.BuildCombined("Quiet Storm", "Velvet Echo", 60000, new Random(99), rules);
        Assert.Equal(a.Steps, b.Steps);
    }
}
