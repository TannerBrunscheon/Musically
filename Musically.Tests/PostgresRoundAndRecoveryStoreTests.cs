using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

[Collection(nameof(RoundPersistenceCollection))]
public sealed class PostgresRoundAndRecoveryStoreTests(RoundPersistenceDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PostgresRoomStateStore_SelectNextTrack_PrefersUnusedActiveTracksAndScopesByProvider()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("HostTracks");
        PostgresRoundStore roundStore = new(fixture.DataSource);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.SelectNextTrackAsync(roomCode));

        Guid inactiveId = await fixture.InsertTrackAsync("Inactive Song", "Inactive Song", "Nobody", "/media/off", false);
        Guid spotifyTrackId = await fixture.InsertTrackAsync("Spotify Only", "Spotify Only", "Band S", null, true, "spotify", "spotify:track:222");

        // Local room must ignore inactive tracks and tracks from other providers ('spotify')
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.SelectNextTrackAsync(roomCode));

        Guid activeLocal1 = await fixture.InsertTrackAsync("Active One (Remaster)", "Active One", "Band 1", "/media/a1", true);
        Guid activeLocal2 = await fixture.InsertTrackAsync("Active Two", "Active Two", "Band 2", "/media/a2", true);

        SelectedTrack preview = await roundStore.SelectNextTrackAsync(roomCode);
        Assert.NotEqual(inactiveId, preview.TrackId);
        Assert.NotEqual(spotifyTrackId, preview.TrackId);
        Assert.Contains(preview.TrackId, new[] { activeLocal1, activeLocal2 });

        StartedRoundRecord r1 = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "___");
        StartedRoundRecord r2 = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 2, 2, 1, "___");

        Assert.NotEqual(r1.Track.TrackId, r2.Track.TrackId);
        Assert.Contains(r1.Track.TrackId, new[] { activeLocal1, activeLocal2 });
        Assert.Contains(r2.Track.TrackId, new[] { activeLocal1, activeLocal2 });
        Assert.Equal("local", r1.Track.ProviderType);
        Assert.Equal("local", r2.Track.ProviderType);

        SelectedTrack fallback = await roundStore.SelectNextTrackAsync(roomCode);
        Assert.Contains(fallback.TrackId, new[] { activeLocal1, activeLocal2 });

        // Spotify room draws only 'spotify' tracks and never 'local' tracks
        PostgresRoomCreationStore creation = new(fixture.DataSource);
        CreateRoomResultDto spotifyRoom = await creation.CreateRoomAsync(
            hostUserId,
            "Spotify Host",
            10,
            "replica-spotify-1",
            "spotify",
            "pl-1");

        SelectedTrack spotifyPreview = await roundStore.SelectNextTrackAsync(spotifyRoom.RoomCode);
        Assert.Equal(spotifyTrackId, spotifyPreview.TrackId);
        Assert.Equal("spotify", spotifyPreview.ProviderType);
        Assert.Equal("spotify:track:222", spotifyPreview.PlaybackUri);

        StartedRoundRecord spotifyRound = await roundStore.StartRoundAsync(spotifyRoom.RoomCode, hostUserId, spotifyRoom.HostToken, 1, 1, 1, "___");
        Assert.Equal(spotifyTrackId, spotifyRound.Track.TrackId);
        Assert.Equal("spotify", spotifyRound.Track.ProviderType);
        Assert.Equal("spotify:track:222", spotifyRound.Track.PlaybackUri);
    }

    [Fact]
    public async Task PostgresRoomStateStore_RoundLifecycleTransitionsAndPlayerConnection()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("HostLifecycle");
        _ = await fixture.InsertTrackAsync("Starlight Boulevard", "Starlight Boulevard", "Echo Valley", "/media/s1", true);

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        string playerSid = Guid.NewGuid().ToString("D");
        await membership.JoinRoomAsPlayerAsync(roomCode, playerSid, null, "Conn Player");

        PostgresRoundStore roundStore = new(fixture.DataSource);
        PostgresPlaybackStateStore playbackStore = new(fixture.DataSource);
        PostgresPlayerPresenceStore presenceStore = new(fixture.DataSource);
        PostgresRoomLifecycleStore lifecycleStore = new(fixture.DataSource);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.StartRoundAsync(roomCode, hostUserId, "bad-token", 1, 1, 1, "___"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            roundStore.StartRoundAsync(roomCode, Guid.NewGuid(), hostToken, 1, 1, 1, "___"));

        StartedRoundRecord round = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "_________ _________");
        Assert.Equal(1, round.RoundNumber);

        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        await playbackStore.MarkPlaybackStartedAsync(roomCode, round.RoundId, startedAt);
        await playbackStore.UpdatePlaybackOffsetAsync(roomCode, round.RoundId, 450, 7200);
        await playbackStore.MarkRoundPausedAsync(roomCode, round.RoundId, startedAt.AddSeconds(8), 7950);
        await playbackStore.MarkRoundResumedAsync(roomCode, round.RoundId, 2500, 7950);
        await presenceStore.UpdatePlayerConnectionAsync(roomCode, playerSid.ToUpperInvariant(), false);
        await roundStore.CompleteRoundAsync(roomCode, round.RoundId, startedAt.AddSeconds(32));
        await lifecycleStore.FinishRoomAsync(roomCode);

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        string? roomStatus = await conn.ExecuteScalarAsync<string>(
            "SELECT status FROM rooms WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });
        bool playerConnected = await conn.ExecuteScalarAsync<bool>(
            "SELECT is_connected FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { RoomCode = roomCode, Sid = playerSid.ToLowerInvariant() });
        (int PausedMs, int DriftMs, int OffsetMs, DateTime? EndedAt) roundRow =
            await conn.QuerySingleAsync<(int, int, int, DateTime?)>(
                """
                SELECT paused_duration_ms, drift_adjustment_ms, last_known_audio_offset_ms, ended_at_utc
                FROM rounds
                WHERE round_id = @RoundId;
                """,
                new { round.RoundId });

        Assert.Equal(nameof(RoomStatus.Finished), roomStatus);
        Assert.False(playerConnected);
        Assert.Equal(2500, roundRow.PausedMs);
        Assert.Equal(450, roundRow.DriftMs);
        Assert.Equal(7950, roundRow.OffsetMs);
        Assert.NotNull(roundRow.EndedAt);
    }

    [Fact]
    public async Task PostgresRoomStateStore_ClaimAbandonedActiveRooms_ClaimsOnlyStaleActiveRoomsAndLoadsFullState()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        Guid trackId = await fixture.InsertTrackAsync("Golden Hour Drive", "Golden Hour Drive", "The Neon Pines", "/media/g1", true);

        (Guid hostId, string staleOtherRoom, string staleOtherToken) = await fixture.CreateHostAndRoomAsync("HostA", "dead-replica");
        (_, string staleSameRoom, string staleSameToken) = await fixture.CreateHostAndRoomAsync("HostB", "new-replica", existingHostId: hostId);
        (_, string liveRoom, string liveToken) = await fixture.CreateHostAndRoomAsync("HostC", "live-replica", existingHostId: hostId);
        (_, string lobbyRoom, _) = await fixture.CreateHostAndRoomAsync("HostD", "dead-replica", existingHostId: hostId);

        PostgresRoundStore roundStore = new(fixture.DataSource);
        PostgresPlaybackStateStore playbackStore = new(fixture.DataSource);
        PostgresRoomRecoveryStore recoveryStore = new(fixture.DataSource);

        StartedRoundRecord roundA = await roundStore.StartRoundAsync(staleOtherRoom, hostId, staleOtherToken, 1, 1, 1, "______ ____ _____");
        StartedRoundRecord roundB = await roundStore.StartRoundAsync(staleSameRoom, hostId, staleSameToken, 1, 1, 1, "______ ____ _____");
        StartedRoundRecord roundC = await roundStore.StartRoundAsync(liveRoom, hostId, liveToken, 1, 1, 1, "______ ____ _____");

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await playbackStore.MarkPlaybackStartedAsync(staleOtherRoom, roundA.RoundId, now.AddSeconds(-15));
        await playbackStore.UpdatePlaybackOffsetAsync(staleOtherRoom, roundA.RoundId, 500, 12000);
        await playbackStore.MarkPlaybackStartedAsync(staleSameRoom, roundB.RoundId, now.AddSeconds(-15));
        await playbackStore.MarkRoundPausedAsync(staleSameRoom, roundB.RoundId, now.AddSeconds(-10), 5000);
        await playbackStore.MarkPlaybackStartedAsync(liveRoom, roundC.RoundId, now.AddSeconds(-2));

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        string solverSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        string nonSolverSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(staleOtherRoom, solverSid, hostId, "Fast Solver");
        await membership.JoinRoomAsPlayerAsync(staleOtherRoom, nonSolverSid, null, "Still Guessing");

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        using RoomEventPersistenceHostedService persistence = new(pgStores.RoomEvents, pgStores.Projector);
        Assert.True(persistence.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 1,
                RoomCode: staleOtherRoom,
                OccurredAtUtc: now.AddSeconds(-11),
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(
                    roundA.RoundId,
                    1,
                    solverSid,
                    Guid.NewGuid(),
                    hostId,
                    "Fast Solver",
                    RevealTarget.Title,
                    3100,
                    912,
                    1)),
            new RoomRelationalProjection(
                RoundNumber: 1,
                AuthoritativeTotalScore: 912,
                DisplayName: "Fast Solver")));
        await persistence.DrainAsync();

        // Age heartbeats for staleOtherRoom, staleSameRoom, and lobbyRoom (> 5s stale). Keep liveRoom fresh.
        await using (NpgsqlConnection ageConn = await fixture.DataSource.OpenConnectionAsync())
        {
            await ageConn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = now() - interval '15 seconds' WHERE room_code = ANY(@Codes);",
                new { Codes = new[] { staleOtherRoom, staleSameRoom, lobbyRoom } });
            await ageConn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = now() WHERE room_code = @LiveCode;",
                new { LiveCode = liveRoom });
        }

        // Two concurrent claim attempts must not double-claim the same abandoned rooms.
        IReadOnlyList<RecoveredRoomRecord>[] results = await Task.WhenAll(
            recoveryStore.ClaimAbandonedActiveRoomsAsync("new-replica", TimeSpan.FromSeconds(5)),
            recoveryStore.ClaimAbandonedActiveRoomsAsync("competitor-replica", TimeSpan.FromSeconds(5)));

        List<RecoveredRoomRecord> allClaimed = results.SelectMany(r => r).ToList();
        Assert.Equal(2, allClaimed.Count);

        RecoveredRoomRecord? recoveredA = Assert.Single(allClaimed, r => r.RoomCode == staleOtherRoom);
        RecoveredRoomRecord? recoveredB = Assert.Single(allClaimed, r => r.RoomCode == staleSameRoom);
        Assert.DoesNotContain(allClaimed, r => r.RoomCode == liveRoom);
        Assert.DoesNotContain(allClaimed, r => r.RoomCode == lobbyRoom);

        Assert.Equal(RoomStatus.Playing, recoveredA.Status);
        Assert.NotNull(recoveredA.CurrentRound);
        Assert.Equal(roundA.RoundId, recoveredA.CurrentRound.RoundId);
        Assert.Equal(trackId, recoveredA.CurrentRound.Track.TrackId);
        Assert.Equal(500, recoveredA.CurrentRound.DriftAdjustmentMs);
        Assert.Equal(12000, recoveredA.CurrentRound.LastKnownAudioOffsetMs);
        Assert.Equal(2, recoveredA.Players.Count);
        RecoveredRoundSolve solve = Assert.Single(recoveredA.CurrentRoundSolves);
        Assert.Equal(solverSid, solve.PlayerSessionId);
        Assert.Equal(912, solve.PointsAwarded);

        Assert.Equal(RoomStatus.Paused, recoveredB.Status);
        Assert.NotNull(recoveredB.CurrentRound);
        Assert.NotNull(recoveredB.CurrentRound.PausedAtUtc);
    }
}
