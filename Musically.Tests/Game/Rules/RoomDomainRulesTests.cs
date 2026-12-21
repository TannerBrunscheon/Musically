using Musically.API.Contracts;
using Musically.API.Game;

namespace Musically.Tests.Game;

public sealed class RoomDomainRulesTests
{
    [Theory]
    [InlineData("ABCD", true)]
    [InlineData("AB12CD34EF56", true)]
    [InlineData("ABC", false)]
    [InlineData("AB-12", false)]
    [InlineData("ABCDEFGHIJKLM", false)]
    [InlineData(null, false)]
    public void IsValidRoomCode_ValidatesFormatAndLength(string? code, bool expected)
    {
        Assert.Equal(expected, RoomDomainRules.IsValidRoomCode(code));
    }

    [Fact]
    public void GroupNames_NormalizeRoomCode()
    {
        Assert.Equal("room:AB12CD:host", RoomDomainRules.HostGroup(" ab12cd "));
        Assert.Equal("room:AB12CD:display", RoomDomainRules.DisplayGroup(" ab12cd "));
        Assert.Equal("room:AB12CD:players", RoomDomainRules.PlayersGroup("ab12cd"));
    }

    [Fact]
    public void CapTopPlayers_SortsByScoreAndCapsAtFifteen()
    {
        IEnumerable<PlayerSummaryDto> players = Enumerable.Range(1, 22)
            .Select(i => new PlayerSummaryDto(Guid.NewGuid(), $"Player{i:00}", i * 100, null, i % 2 == 0));

        IReadOnlyList<PlayerSummaryDto> top = RoomDomainRules.CapTopPlayers(players);

        Assert.Equal(15, top.Count);
        Assert.Equal(2200, top[0].TotalScore);
        Assert.Equal(800, top[^1].TotalScore);
    }
}
