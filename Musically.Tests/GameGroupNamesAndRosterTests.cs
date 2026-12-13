using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.Tests.Infrastructure;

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
        InMemoryStoreBundle stores = new();
        Guid hostId = Guid.NewGuid();
        Guid otherHostId = Guid.NewGuid();

        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(hostId, "DJ Tanner", 99, "node-1");
        Assert.True(GameGroupNames.IsValidRoomCode(created.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(created.HostToken));

        (RoomSyncSnapshotDto hostSync, _) = await stores.RoomMembership.JoinRoomAsHostWithMetadataAsync(
            created.RoomCode,
            created.HostToken,
            hostId);
        Assert.Equal(20, hostSync.TotalRounds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostWithMetadataAsync(created.RoomCode, "wrong-token", hostId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostWithMetadataAsync(created.RoomCode, created.HostToken, otherHostId));

        (CreateRoomResultDto recovered, _, _) = await stores.RoomMembership.RecoverHostTokenWithMetadataAsync(created.RoomCode, hostId);
        Assert.NotEqual(created.HostToken, recovered.HostToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostWithMetadataAsync(created.RoomCode, created.HostToken, hostId));

        string sessionId = Guid.NewGuid().ToString("D");
        var join = await stores.RoomMembership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            sessionId,
            userId: null,
            displayName: "Guest One");

        Assert.Single(join.TopPlayers);
        Assert.NotEqual(Guid.Parse(sessionId), join.TopPlayers[0].PlayerId);
        Assert.False(join.TopPlayers[0].IsRegistered);

        // Display token minted on CreateRoom authorizes read-only Stage join & pagination
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));
        (RoomSyncSnapshotDto displaySnap, _) = await stores.RoomMembership.JoinRoomAsDisplayWithMetadataAsync(
            created.RoomCode,
            created.DisplayToken!);
        Assert.Null(displaySnap.HostPlaybackProvider);
        Assert.Null(displaySnap.HostPlaybackUri);
        Assert.Null(displaySnap.HostActiveSong);

        RoomPlayersPageDto displayPage = await stores.RoomRoster.GetDisplayPlayersPageAsync(
            created.RoomCode,
            created.DisplayToken!,
            page: 1,
            pageSize: 10);
        Assert.Equal(1, displayPage.TotalCount);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, "bad-display-token"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomRoster.GetDisplayPlayersPageAsync(created.RoomCode, "bad-display-token"));

        string nextDisplayToken = Musically.API.Security.SecurityGuards.GenerateHostToken();
        await stores.RoomLifecycle.UpdateDisplayTokenHashAsync(
            created.RoomCode,
            Musically.API.Security.SecurityGuards.HashHostToken(nextDisplayToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsDisplayWithMetadataAsync(created.RoomCode, created.DisplayToken!));
        (RoomSyncSnapshotDto rotatedDisplaySnap, _) = await stores.RoomMembership.JoinRoomAsDisplayWithMetadataAsync(
            created.RoomCode,
            nextDisplayToken);
        Assert.Equal(created.RoomCode, rotatedDisplaySnap.RoomCode);
    }
}
