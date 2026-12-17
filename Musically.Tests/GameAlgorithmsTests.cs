using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.Tests;

public sealed class GameAlgorithmsTests
{
    [Theory]
    [InlineData("Midnight Skyline (Radio Edit)", "Midnight Skyline")]
    [InlineData("Electric Harbor - Live", "Electric Harbor")]
    [InlineData("Starlight Boulevard (2024 Remaster)", "Starlight Boulevard")]
    [InlineData("Song Title (2011 Remastered)", "Song Title")]
    [InlineData("Song Title (Acoustic Version)", "Song Title")]
    [InlineData("Song Title [Deluxe Edition]", "Song Title")]
    [InlineData("Song Title (Bonus Track)", "Song Title")]
    [InlineData("Song Title (feat. Guest) [Deluxe Edition] - 2024 Remaster", "Song Title (feat. Guest)")]
    [InlineData("Song Title (feat. Guest) (Radio Edit)", "Song Title (feat. Guest)")]
    [InlineData("Song Title - feat. Guest (2024 Remaster)", "Song Title - feat. Guest")]
    [InlineData("Song Title - Live (Bonus Track)", "Song Title")]
    [InlineData("Song Title (Live (2024 Remaster))", "Song Title")]
    [InlineData("Song Title - Live at Red Rocks (2023)", "Song Title")]
    [InlineData("Song Title - Live (At Red Rocks - 2023)", "Song Title")]
    [InlineData("  Spaces Around (Radio Edit)  ", "Spaces Around")]
    public void TitleSanitizer_StripsTrailingTagsIteratively(string rawTitle, string expected)
    {
        string result = TitleSanitizer.Sanitize(rawTitle);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Runaway (feat. Pusha T)", "Runaway (feat. Pusha T)")]
    [InlineData("Runaway [ft. Pusha T]", "Runaway [ft. Pusha T]")]
    [InlineData("Runaway - feat. Pusha T", "Runaway - feat. Pusha T")]
    [InlineData("Runaway (featuring Pusha T)", "Runaway (featuring Pusha T)")]
    [InlineData("Runaway [FEAT. Pusha T]", "Runaway [FEAT. Pusha T]")]
    [InlineData("I Want You (She's So Heavy)", "I Want You (She's So Heavy)")]
    [InlineData("(I Can't Get No) Satisfaction", "(I Can't Get No) Satisfaction")]
    [InlineData("Don't You (Forget About Me)", "Don't You (Forget About Me)")]
    [InlineData("Spider-Man", "Spider-Man")]
    [InlineData("Part I - Part II", "Part I - Part II")]
    [InlineData("Part I - Part II (Live)", "Part I - Part II")]
    [InlineData("Oliver's Army", "Oliver's Army")]
    [InlineData("Live Forever", "Live Forever")]
    [InlineData("Live and Let Die", "Live and Let Die")]
    [InlineData("Deliver Us", "Deliver Us")]
    [InlineData("Bonus Round", "Bonus Round")]
    [InlineData("Version 2.0", "Version 2.0")]
    [InlineData("Gift", "Gift")]
    [InlineData("(Live Forever)", "(Live Forever)")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void TitleSanitizer_PreservesNonTagHyphensParenthesesAndWordBoundaries(string? rawTitle, string expected)
    {
        string result = TitleSanitizer.Sanitize(rawTitle);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("  Café   Déjà-Vu! ", "cafe dejavu")]
    [InlineData("Beyoncé", "beyonce")]
    [InlineData("Motörhead: Ace of Spades?", "motorhead ace of spades")]
    [InlineData("Rock & Roll, Pt. 2", "rock roll pt 2")]
    [InlineData("Don't Stop!", "dont stop")]
    [InlineData("A$AP", "aap")]
    [InlineData("Ke$ha & Co.", "keha co")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void GuessMatcher_NormalizeStripsDiacriticsPunctuationAndCollapsesWhitespace(string? input, string expected)
    {
        Assert.Equal(expected, GuessMatcher.Normalize(input));
    }

    [Fact]
    public void GuessMatcher_EnforcesDamerauLevenshteinThresholdsAndLeadingThe()
    {
        // Length <= 4: exact match only (distance 0)
        Assert.True(GuessMatcher.IsMatch("help", "Help!"));
        Assert.False(GuessMatcher.IsMatch("hepl", "Help"));
        Assert.False(GuessMatcher.IsMatch("halp", "Help"));
        Assert.False(GuessMatcher.IsMatch("helps", "Help"));

        // Leading "the": "The Wall" -> "wall" (len 4 => exact), "the wall" (len 8 => <= 1)
        Assert.True(GuessMatcher.IsMatch("wall", "The Wall"));
        Assert.True(GuessMatcher.IsMatch("the wall", "The Wall"));
        Assert.True(GuessMatcher.IsMatch("the wll", "The Wall"));
        Assert.False(GuessMatcher.IsMatch("ball", "The Wall"));

        // Length 5..9: distance <= 1 (substitution, insertion, deletion, adjacent transposition)
        Assert.True(GuessMatcher.IsMatch("thriler", "Thriller"));   // deletion (1)
        Assert.True(GuessMatcher.IsMatch("thrilller", "Thriller")); // insertion (1)
        Assert.True(GuessMatcher.IsMatch("thrallor", "Thriller") == false); // 2 substitutions
        Assert.True(GuessMatcher.IsMatch("thrillre", "Thriller"));  // transposition (1)
        Assert.True(GuessMatcher.IsMatch("qeuen", "Queen"));        // transposition (1)
        Assert.False(GuessMatcher.IsMatch("qeun", "Queen"));        // transposition + deletion (2)

        // Length >= 10: distance <= 2
        Assert.True(GuessMatcher.IsMatch("bohemain rhapsody", "Bohemian Rhapsody"));  // 1 transposition
        Assert.True(GuessMatcher.IsMatch("bohemain rapsody", "Bohemian Rhapsody"));   // transposition + deletion (2)
        Assert.False(GuessMatcher.IsMatch("bohemain rapsdy", "Bohemian Rhapsody"));   // 3 edits

        // Leading "the" with longer title & non-"the" word guard
        Assert.True(GuessMatcher.IsMatch("midle", "The Middle"));
        Assert.False(GuessMatcher.IsMatch("re", "There"));

        // Space-omitted, extra-space, and '$' normalization tolerance
        Assert.True(GuessMatcher.IsMatch("ido", "I Do"));
        Assert.False(GuessMatcher.IsMatch("idol", "I Do"));
        Assert.True(GuessMatcher.IsMatch("wewillrockyou", "We Will Rock You"));
        Assert.True(GuessMatcher.IsMatch("thechain", "The Chain"));
        Assert.True(GuessMatcher.IsMatch("bigday", "The Big Day"));
        Assert.True(GuessMatcher.IsMatch("a$ap", "A$AP"));
        Assert.True(GuessMatcher.IsMatch("aap", "A$AP"));
        Assert.True(GuessMatcher.IsMatch("a $ a p", "A$AP"));
        Assert.True(GuessMatcher.IsMatch("a a p", "A$AP"));
        Assert.True(GuessMatcher.IsMatch("star light", "Starlight"));
        Assert.True(GuessMatcher.IsMatch("st ar", "Star"));

        // Empty / punctuation-only guards
        Assert.False(GuessMatcher.IsMatch("", "Help"));
        Assert.False(GuessMatcher.IsMatch("...", "Help"));
        Assert.False(GuessMatcher.IsMatch("$$$", "Help"));
        Assert.False(GuessMatcher.IsMatch("Help", ""));
        Assert.False(GuessMatcher.IsMatch("Help", "!!!"));
        Assert.False(GuessMatcher.IsMatch(null, null));
    }

    [Theory]
    [InlineData("ab", "ba", 1)]
    [InlineData("ca", "abc", 2)]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("", "abc", 3)]
    [InlineData("abc", "", 3)]
    public void GuessMatcher_DamerauLevenshteinComputesTrueEditDistance(string source, string target, int expected)
    {
        Assert.Equal(expected, GuessMatcher.DamerauLevenshtein(source, target));
    }

    [Theory]
    [InlineData(0, 30000, 1000)]
    [InlineData(-500, 30000, 1000)]
    [InlineData(1000, 30000, 971)]
    [InlineData(15000, 30000, 575)]
    [InlineData(30000, 30000, 150)]
    [InlineData(45000, 30000, 150)]
    [InlineData(5000, 0, 150)]
    [InlineData(5000, -100, 150)]
    public void ScoreCalculator_ClampsAndCalculatesFlooredDecayScore(int elapsedMs, int durationMs, int expected)
    {
        int points = ScoreCalculator.CalculatePoints(elapsedMs, durationMs);

        Assert.Equal(expected, points);
    }

    [Theory]
    [InlineData(0, 60000, 500)]
    [InlineData(30000, 60000, 287)]
    [InlineData(60000, 60000, 75)]
    [InlineData(75000, 60000, 75)]
    public void ScoreCalculator_CalculatePartPoints_AwardsHalfPoolPerPartOver60s(int elapsedMs, int durationMs, int expected)
    {
        Assert.Equal(expected, ScoreCalculator.CalculatePartPoints(elapsedMs, durationMs));
    }

    [Fact]
    public void RevealScheduleBuilder_BuildCombined_InterleavesTitleAndArtistOver60sFromOneBag()
    {
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
            "Starlight Boulevard",
            "Echo Valley",
            durationMs: 60000,
            rng: new Random(42));

        Assert.Equal("_________ _________", schedule.InitialTitleMask);
        Assert.Equal("____ ______", schedule.InitialArtistMask);
        Assert.Empty(schedule.GetRevealedAtOrBefore(7999));

        Assert.Contains(schedule.Steps, s => s.Target == RevealTarget.Title);
        Assert.Contains(schedule.Steps, s => s.Target == RevealTarget.Artist);
        Assert.Equal("Starlight Boulevard", schedule.BuildTitleMaskAt(56000));
        Assert.Equal("Echo Valley", schedule.BuildArtistMaskAt(56000));
    }

    [Fact]
    public void GuessMatcher_IsArtistMatch_MatchesFullOrCreditedCollaboratorsButNotAmpersandFragments()
    {
        Assert.True(GuessMatcher.IsArtistMatch("daft punk", "Daft Punk, Pharrell Williams"));
        Assert.True(GuessMatcher.IsArtistMatch("Pharrell Williams", "Daft Punk, Pharrell Williams"));
        Assert.True(GuessMatcher.IsArtistMatch("glass and cedar", "glass & cedar"));
        Assert.True(GuessMatcher.IsArtistMatch("glass & cedar", "glass & cedar"));
        Assert.False(GuessMatcher.IsArtistMatch("glass", "glass & cedar"));
    }
}
