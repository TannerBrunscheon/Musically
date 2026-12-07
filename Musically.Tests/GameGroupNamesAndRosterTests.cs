using Musically.API.Contracts;
using Musically.API.Hubs;

namespace Musically.Tests;

public sealed class GameGroupNamesAndRosterTests
{
    [Fact]
    public void GroupNames_NormalizeRoomCode()
    {
        Assert.Equal("room:AB12CD:host", GameGroupNames.HostGroup(" ab12cd "));
        Assert.Equal("room:AB12CD:display", GameGroupNames.DisplayGroup(" ab12cd "));
        Assert.Equal("room:AB12CD:players", GameGroupNames.PlayersGroup("ab12cd"));
    }

    [Theory]
    [InlineData("ABCD", true)]
    [InlineData("AB12CD34EF56", true)]
    [InlineData("ABC", false)]
    [InlineData("AB-12", false)]
    [InlineData("ABCDEFGHIJKLM", false)]
    [InlineData(null, false)]
    public void IsValidRoomCode_ValidatesFormatAndLength(string? code, bool expected)
    {
        Assert.Equal(expected, GameGroupNames.IsValidRoomCode(code));
    }

    [Fact]
    public void CapTopPlayers_SortsByScoreAndCapsAtFifteen()
    {
        IEnumerable<PlayerSummaryDto> players = Enumerable.Range(1, 22)
            .Select(i => new PlayerSummaryDto(Guid.NewGuid(), $"Player{i:00}", i * 100, null, i % 2 == 0));

        IReadOnlyList<PlayerSummaryDto> top = GameGroupNames.CapTopPlayers(players);

        Assert.Equal(15, top.Count);
        Assert.Equal(2200, top[0].TotalScore);
        Assert.Equal(800, top[^1].TotalScore);
    }

    [Fact]
    public async Task InMemoryRoomDirectory_EnforcesHostTokensRecoveryAndPublicPlayerIds()
    {
        InMemoryRoomDirectoryService directory = new();
        Guid hostId = Guid.NewGuid();
        Guid otherHostId = Guid.NewGuid();

        CreateRoomResultDto created = await directory.CreateRoomAsync(hostId, "DJ Tanner", 99, "node-1");
        Assert.True(GameGroupNames.IsValidRoomCode(created.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(created.HostToken));

        RoomSyncSnapshotDto hostSync = await directory.JoinRoomAsHostAsync(
            created.RoomCode,
            created.HostToken,
            hostId);
        Assert.Equal(20, hostSync.TotalRounds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsHostAsync(created.RoomCode, "wrong-token", hostId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, otherHostId));

        (CreateRoomResultDto recovered, _) = await directory.RecoverHostTokenAsync(created.RoomCode, hostId);
        Assert.NotEqual(created.HostToken, recovered.HostToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, hostId));

        string sessionId = Guid.NewGuid().ToString("D");
        PlayerJoinResult join = await directory.JoinRoomAsPlayerAsync(
            created.RoomCode,
            sessionId,
            userId: null,
            displayName: "Guest One");

        Assert.Single(join.TopPlayers);
        Assert.NotEqual(Guid.Parse(sessionId), join.TopPlayers[0].PlayerId);
        Assert.False(join.TopPlayers[0].IsRegistered);

        // Display token minted on CreateRoom authorizes read-only Stage join & pagination
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));
        (RoomSyncSnapshotDto displaySnap, _) = await directory.JoinRoomAsDisplayWithMetadataAsync(
            created.RoomCode,
            created.DisplayToken!);
        Assert.Null(displaySnap.HostPlaybackProvider);
        Assert.Null(displaySnap.HostPlaybackUri);
        Assert.Null(displaySnap.HostActiveSong);

        RoomPlayersPageDto displayPage = await directory.GetDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10);
        Assert.Equal(1, displayPage.TotalCount);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, "bad-display-token"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.GetDisplayPlayersPageAsync(created.RoomCode, "bad-display-token"));

        string nextDisplayToken = Musically.API.Security.SecurityGuards.GenerateHostToken();
        await directory.UpdateDisplayTokenHashAsync(
            created.RoomCode,
            Musically.API.Security.SecurityGuards.HashHostToken(nextDisplayToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, created.DisplayToken!));
        (RoomSyncSnapshotDto rotatedDisplaySnap, _) = await directory.JoinRoomAsDisplayWithMetadataAsync(
            created.RoomCode,
            nextDisplayToken);
        Assert.Equal(created.RoomCode, rotatedDisplaySnap.RoomCode);
    }
}
