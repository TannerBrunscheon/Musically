using Musically.API.Contracts;
using Musically.API.Game;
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

    [Fact]
    public async Task InMemoryRoomDirectory_EnforcesHostTokensRecoveryAndPublicPlayerIds()
    {
        InMemoryStoreBundle stores = new();
        Guid hostId = Guid.NewGuid();
        Guid otherHostId = Guid.NewGuid();

        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(hostId, "DJ Tanner", 99, "node-1");
        Assert.True(RoomDomainRules.IsValidRoomCode(created.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(created.HostToken));

        string hostRoomCode = await stores.RoomMembership.JoinRoomAsHostAsync(
            created.RoomCode,
            created.HostToken,
            hostId);
        Assert.Equal(created.RoomCode, hostRoomCode);
        RoomSyncSnapshotDto hostSnap = await stores.RoomMembership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!);
        Assert.Equal(20, hostSnap.TotalRounds);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostAsync(created.RoomCode, "wrong-token", hostId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, otherHostId));

        CreateRoomResultDto recovered = await stores.RoomMembership.RecoverHostTokenAsync(created.RoomCode, hostId);
        Assert.NotEqual(created.HostToken, recovered.HostToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, hostId));

        string sessionId = Guid.NewGuid().ToString("D");
        PlayerJoinDirectoryResult join = await stores.RoomMembership.JoinRoomAsPlayerAsync(
            created.RoomCode,
            sessionId,
            userId: null,
            displayName: "Guest One");

        Assert.Equal(1, join.ActivePlayerCount);
        Assert.Equal(0, join.CallerTotalScore);
        Assert.NotEqual(Guid.Parse(sessionId), join.CallerPublicPlayerId);

        // Display token minted on CreateGameRoom authorizes read-only Stage join with spoiler-free roster
        Assert.False(string.IsNullOrWhiteSpace(created.DisplayToken));
        RoomSyncSnapshotDto displaySnap = await stores.RoomMembership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!);
        Assert.Null(displaySnap.HostPlaybackProvider);
        Assert.Null(displaySnap.HostPlaybackUri);
        Assert.Null(displaySnap.HostActiveSong);
        PlayerSummaryDto displayPlayer = Assert.Single(displaySnap.TopPlayers);
        Assert.Equal(join.CallerPublicPlayerId, displayPlayer.PlayerId);
        Assert.False(displayPlayer.IsRegistered);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsDisplayAsync(created.RoomCode, "bad-display-token"));

        string nextDisplayToken = Musically.API.Security.SecurityGuards.GenerateHostToken();
        await stores.RoomLifecycle.UpdateDisplayTokenHashAsync(
            created.RoomCode,
            Musically.API.Security.SecurityGuards.HashHostToken(nextDisplayToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsDisplayAsync(created.RoomCode, created.DisplayToken!));
        RoomSyncSnapshotDto rotatedDisplaySnap = await stores.RoomMembership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            nextDisplayToken);
        Assert.Equal(created.RoomCode, rotatedDisplaySnap.RoomCode);
    }
}
