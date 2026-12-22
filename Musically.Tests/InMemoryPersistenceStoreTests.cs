using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.InMemory;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.InMemory;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests;

public sealed class InMemoryPersistenceStoreTests
{
    [Fact]
    public async Task InMemoryRoomStateStore_SelectsUnusedTracksFallsBackAndVerifiesHost()
    {
        SelectedTrack trackA = new(Guid.NewGuid(), "Track A (Live)", "Track A", "Artist 1", null, "local", "/media/a", 0, 30000);
        SelectedTrack trackB = new(Guid.NewGuid(), "Track B", "Track B", "Artist 2", null, "local", "/media/b", 0, 30000);

        InMemoryRoomDatabase emptyDb = new([]);
        InMemoryRoundStore emptyRoundStore = new(emptyDb);
        await Assert.ThrowsAsync<InvalidOperationException>(() => emptyRoundStore.SelectNextTrackAsync("ABCD"));

        InMemoryRoomDatabase db = new([trackA, trackB]);
        InMemoryRoundStore roundStore = new(db);
        InMemoryPlaybackStateStore playbackStore = new(db);
        InMemoryRoomLifecycleStore lifecycleStore = new(db);
        InMemoryPlayerPresenceStore presenceStore = new(db);

        Guid hostUserId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        db.RegisterRoom("ABCD", hostUserId, SecurityGuards.HashHostToken(hostToken), 5, "local-1");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.StartRoundAsync("ABCD", hostUserId, "wrong-token", 1, 1, 1, "_____"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.StartRoundAsync("ABCD", Guid.NewGuid(), hostToken, 1, 1, 1, "_____"));

        StartedRoundRecord round1 = await roundStore.StartRoundAsync("ABCD", hostUserId, hostToken, 1, 1, 1, "_______");
        StartedRoundRecord round2 = await roundStore.StartRoundAsync("ABCD", hostUserId, hostToken, 2, 2, 1, "_______");
        Assert.NotEqual(round1.Track.TrackId, round2.Track.TrackId);

        // Exhausted -> falls back cleanly to one of the active tracks.
        StartedRoundRecord round3 = await roundStore.StartRoundAsync("ABCD", hostUserId, hostToken, 3, 3, 1, "_______");
        Assert.Contains(round3.Track.TrackId, new[] { trackA.TrackId, trackB.TrackId });

        await playbackStore.MarkPlaybackStartedAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow);
        await playbackStore.MarkRoundPausedAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow, 4500);
        await playbackStore.MarkRoundResumedAsync("ABCD", round1.RoundId, 1200, 4500);
        await playbackStore.UpdatePlaybackOffsetAsync("ABCD", round1.RoundId, 500, 8000);
        await presenceStore.UpdatePlayerConnectionAsync("ABCD", Guid.NewGuid().ToString("D"), true);
        await roundStore.CompleteRoundAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow);
        await lifecycleStore.FinishRoomAsync("ABCD");
        await lifecycleStore.UpdateHeartbeatAsync("ABCD", "local-1");
        await lifecycleStore.UpdateHeartbeatsAsync(["ABCD"], "local-1");
    }

    [Fact]
    public async Task InMemoryModerationStore_PersistScoreAdjustmentAndKick_UpdatesScoresEvictsAndBlocksRejoin()
    {
        InMemoryStoreBundle stores = new();
        Guid hostId = Guid.NewGuid();
        Guid bobUserId = Guid.NewGuid();
        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(hostId, "Mod Host", 5, "node-1");

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        PlayerJoinDirectoryResult aliceJoin = await stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "Alice");
        PlayerJoinDirectoryResult bobJoin = await stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, bobUserId, "Bob");

        await stores.Moderation.PersistScoreAdjustmentAsync(new ScoreAdjustmentPersistenceRequest(
            created.RoomCode,
            aliceSid,
            aliceJoin.CallerPublicPlayerId,
            GameRoundNumber: 1,
            DeltaPoints: 250,
            ResultingRoundScore: 250,
            Reason: "bonus",
            AdjustedByUserId: hostId,
            UpdateActiveRoundScore: true,
            PersistRoundSummaryScores: false,
            [new PlayerScoreSnapshotRecord(aliceSid, 250, 250, 250, 1250, 0)]));

        PlayerJoinDirectoryResult aliceAfterAdjust = await stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "Alice");
        Assert.Equal(1250, aliceAfterAdjust.CallerTotalScore);

        await stores.Moderation.PersistPlayerKickAsync(new KickPlayerPersistenceRequest(
            created.RoomCode,
            bobSid,
            bobJoin.CallerPublicPlayerId,
            bobUserId,
            "Bob",
            hostId,
            "disruptive",
            RecomputedCompletedRounds: [],
            RemainingRoundSnapshots: [],
            RemainingTotalScores: [(aliceSid, 900)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "Bob"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, Guid.NewGuid().ToString("D"), bobUserId, "Bob"));

        PlayerJoinDirectoryResult aliceAfterKick = await stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "Alice");
        Assert.Equal(900, aliceAfterKick.CallerTotalScore);
        Assert.Equal(1, aliceAfterKick.ActivePlayerCount);
    }

    [Fact]
    public async Task InMemoryRoomLifecycleStore_UpdateRoomOptions_PersistsAndClampsIntoSnapshots()
    {
        InMemoryStoreBundle stores = new();
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(hostId, "Opt Host", 5, "node-1");

        await stores.RoomLifecycle.UpdateRoomOptionsAsync(new RoomOptionsPersistenceRequest(
            created.RoomCode,
            ScoringMode.Relative,
            EndSongEarlyEnabled: false,
            AutoAdvanceEnabled: true,
            SummaryDurationMs: 999999,
            ScoreboardRevealIntervalMs: 1000));

        string hostRoomCode = await stores.RoomMembership.JoinRoomAsHostAsync(
            created.RoomCode,
            created.HostToken,
            hostId);
        Assert.Equal(created.RoomCode, hostRoomCode);

        RoomSyncSnapshotDto snap = await stores.RoomMembership.JoinRoomAsDisplayAsync(
            created.RoomCode,
            created.DisplayToken!);
        Assert.Equal(ScoringMode.Relative, snap.ScoringMode);
        Assert.NotNull(snap.RoomOptions);
        Assert.Equal(EndSongEarlyMode.Off, snap.RoomOptions!.Pacing.EndSongEarlyMode);
        Assert.True(snap.RoomOptions.AutoAdvanceEnabled);
        Assert.Equal(RoomRuntimeState.MaxSummaryDurationMs, snap.RoomOptions.SummaryDurationMs);
        Assert.Equal(1000, snap.RoomOptions.ScoreboardRevealIntervalMs);
    }

    [Fact]
    public async Task InMemoryRoomRosterReader_GetRoomPlayersPage_EnforcesHostAuthAndConnectedPagination()
    {
        InMemoryStoreBundle stores = new();
        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await stores.RoomCreation.CreateRoomAsync(hostId, "Roster Host", 5, "node-1");

        List<string> sessionIds = [];
        for (int i = 1; i <= 12; i++)
        {
            string sid = Guid.NewGuid().ToString("D");
            sessionIds.Add(sid);
            await stores.RoomMembership.JoinRoomAsPlayerAsync(created.RoomCode, sid, null, $"Player_{i:D2}");
        }

        await stores.PlayerPresence.UpdatePlayerConnectionAsync(created.RoomCode, sessionIds[0], isConnected: false);
        await stores.PlayerPresence.UpdatePlayerConnectionAsync(created.RoomCode, sessionIds[1], isConnected: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            stores.RoomRoster.GetRoomPlayersPageAsync(created.RoomCode, Guid.NewGuid(), page: 1, pageSize: 4));

        RoomPlayersPageDto page1 = await stores.RoomRoster.GetRoomPlayersPageAsync(created.RoomCode, hostId, page: 1, pageSize: 4);
        RoomPlayersPageDto page3 = await stores.RoomRoster.GetRoomPlayersPageAsync(created.RoomCode, hostId, page: 3, pageSize: 4);

        Assert.Equal(10, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(4, page1.Players.Count);
        Assert.Equal(2, page3.Players.Count);
    }
}
