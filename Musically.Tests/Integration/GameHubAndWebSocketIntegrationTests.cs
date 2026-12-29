using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Contracts;

namespace Musically.Tests.Integration;

public sealed class GameHubAndWebSocketIntegrationTests : ApiIntegrationTestBase
{
    [Fact]
    public async Task WebSocketOriginGuard_BlocksMissingOrUntrustedOrigin()
    {
        await using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        using HttpRequestMessage missingOriginWs = new(HttpMethod.Get, "/hubs/game");
        missingOriginWs.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        missingOriginWs.Headers.TryAddWithoutValidation("Upgrade", "websocket");
        HttpResponseMessage missingResp = await client.SendAsync(missingOriginWs);
        Assert.Equal(HttpStatusCode.Forbidden, missingResp.StatusCode);

        using HttpRequestMessage evilOriginWs = new(HttpMethod.Get, "/hubs/game");
        evilOriginWs.Headers.TryAddWithoutValidation("Connection", "Upgrade");
        evilOriginWs.Headers.TryAddWithoutValidation("Upgrade", "websocket");
        evilOriginWs.Headers.Add("Origin", "https://evil.example");
        HttpResponseMessage evilResp = await client.SendAsync(evilOriginWs);
        Assert.Equal(HttpStatusCode.Forbidden, evilResp.StatusCode);
    }

    [Fact]
    public async Task GameHub_AllowsGuestPlayerJoinAndBlocksAnonymousHostCalls()
    {
        TestUserContext hostContext = new() { IsAuthenticated = true, UserId = Guid.NewGuid() };
        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: hostContext);

        // 1. Authenticated host creates room and listens for RoomRosterUpdated
        TaskCompletionSource<(int Count, IReadOnlyList<PlayerSummaryDto> TopPlayers)> rosterTcs = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using HubConnection hostConnection = CreateHubConnection(factory);

        hostConnection.On<int, IReadOnlyList<PlayerSummaryDto>>("RoomRosterUpdated", (count, top) =>
        {
            rosterTcs.TrySetResult((count, top));
        });

        await hostConnection.StartAsync();
        CreateRoomResultDto room = await hostConnection.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "Tanner",
            10,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);
        Assert.False(string.IsNullOrWhiteSpace(room.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(room.HostToken));

        // 2. Disconnect authenticated host state -> simulate anonymous guest on a second connection
        hostContext.IsAuthenticated = false;
        TaskCompletionSource<RoomSyncSnapshotDto> guestSyncTcs = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using HubConnection guestConnection = CreateHubConnection(factory);

        guestConnection.On<RoomSyncSnapshotDto>("FullStateSync", snapshot =>
        {
            guestSyncTcs.TrySetResult(snapshot);
        });

        await guestConnection.StartAsync();

        // Anonymous guest MUST NOT be allowed to invoke Host methods
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync<CreateRoomResultDto>(
                "CreateGameRoom",
                "Intruder",
                10,
                1,
                "local",
                null,
                null,
                ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null));
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken));

        // Anonymous guest CAN join the room cleanly (even with uppercase UUIDv4 -> normalized to lowercase)
        string guestSessionId = Guid.NewGuid().ToString("D").ToUpperInvariant();
        await guestConnection.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionId, "Guest Golfer");
        await guestConnection.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionId.ToLowerInvariant(), "Guest Golfer Updated");

        RoomSyncSnapshotDto snapshot = await guestSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(room.RoomCode, snapshot.RoomCode);
        Assert.Null(snapshot.HostPlaybackUri);
        Assert.Single(snapshot.TopPlayers);
        Assert.NotEqual(Guid.Parse(guestSessionId), snapshot.TopPlayers[0].PlayerId);

        (int activeCount, IReadOnlyList<PlayerSummaryDto> roster) = await rosterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, activeCount);
        Assert.Single(roster);

        // Anonymous caller cannot call JoinRoomAsHost, RecoverHostToken, or GetRoomPlayersPage either
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken));
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync<CreateRoomResultDto>("RecoverHostToken", room.RoomCode));
        await Assert.ThrowsAsync<HubException>(() =>
            guestConnection.InvokeAsync<RoomPlayersPageDto>("GetRoomPlayersPage", room.RoomCode, 1, 12));

        // Authenticated non-host caller MUST NOT inspect another host's room roster
        hostContext.IsAuthenticated = true;
        hostContext.UserId = Guid.NewGuid();
        await using HubConnection otherUserConnection = CreateHubConnection(factory);
        await otherUserConnection.StartAsync();
        await Assert.ThrowsAsync<HubException>(() =>
            otherUserConnection.InvokeAsync<RoomPlayersPageDto>("GetRoomPlayersPage", room.RoomCode, 1, 12));

        // Authenticated host can JoinRoomAsHost, RecoverHostToken, and paginate their room roster
        RoomPlayersPageDto hostPage = await hostConnection.InvokeAsync<RoomPlayersPageDto>("GetRoomPlayersPage", room.RoomCode, 1, 12);
        Assert.Equal(1, hostPage.TotalCount);
        Assert.Single(hostPage.Players);

        await hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken);
        CreateRoomResultDto recovered = await hostConnection.InvokeAsync<CreateRoomResultDto>("RecoverHostToken", room.RoomCode);
        Assert.Equal(room.RoomCode, recovered.RoomCode);
        Assert.NotEqual(room.HostToken, recovered.HostToken);
        await hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, recovered.HostToken);
        await Assert.ThrowsAsync<HubException>(() =>
            hostConnection.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken));
    }
}
