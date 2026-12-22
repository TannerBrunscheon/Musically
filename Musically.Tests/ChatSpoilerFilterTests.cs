using Musically.API.Game.Chat;
using Xunit;

namespace Musically.Tests;

public sealed class ChatSpoilerFilterTests
{
    [Theory]
    [InlineData("Bohemian Rhapsody")]
    [InlineData("i think its bohemian rapsody!")]
    [InlineData("Queen")]
    [InlineData("definitely quenn lol")]
    [InlineData("Bohemian Rhapsody (Remastered 2011)")]
    public void DetectSpoiler_BlocksTitleAndArtistVariantsDuringActiveSong(string message)
    {
        string? result = ChatSpoilerFilter.DetectSpoiler(
            message,
            isActiveSongPhase: true,
            activeTitle: "Bohemian Rhapsody (2011 Remaster)",
            activeArtist: "Queen",
            hiddenThemeAnswer: null);

        Assert.NotNull(result);
    }

    [Fact]
    public void DetectSpoiler_AllowsSongTitleAndArtistOutsideActiveSongPhase()
    {
        string? result = ChatSpoilerFilter.DetectSpoiler(
            "I loved Bohemian Rhapsody by Queen!",
            isActiveSongPhase: false,
            activeTitle: "Bohemian Rhapsody",
            activeArtist: "Queen",
            hiddenThemeAnswer: null);

        Assert.Null(result);
    }

    [Fact]
    public void DetectSpoiler_BlocksHiddenThemeAnswerEvenOutsideActiveSongPhase()
    {
        string? result = ChatSpoilerFilter.DetectSpoiler(
            "oh this is definitely 90s grunge",
            isActiveSongPhase: false,
            activeTitle: "Smells Like Teen Spirit",
            activeArtist: "Nirvana",
            hiddenThemeAnswer: "90s Grunge");

        Assert.Equal("theme", result);
    }

    [Fact]
    public void DetectSpoiler_BlocksFeaturedArtistSeparately()
    {
        string? result = ChatSpoilerFilter.DetectSpoiler(
            "sounds like Bruno Mars on this track",
            isActiveSongPhase: true,
            activeTitle: "Uptown Funk",
            activeArtist: "Mark Ronson feat. Bruno Mars",
            hiddenThemeAnswer: null);

        Assert.Equal("artist", result);
    }

    [Theory]
    [InlineData("hi")]
    [InlineData("lol good round")]
    [InlineData("who else knows this one?")]
    [InlineData("yes!")]
    public void DetectSpoiler_AllowsNormalBanter(string message)
    {
        string? result = ChatSpoilerFilter.DetectSpoiler(
            message,
            isActiveSongPhase: true,
            activeTitle: "Bohemian Rhapsody",
            activeArtist: "Queen",
            hiddenThemeAnswer: "Classic Rock Anthems");

        Assert.Null(result);
    }
}
