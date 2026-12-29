using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Music.Spotify;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class HostUpNextAndReleaseYearTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    [Theory]
    [InlineData("2024-05-17", 2024)]
    [InlineData("1999-12", 1999)]
    [InlineData("1984", 1984)]
    [InlineData("  2005-01-01  ", 2005)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("abcd", null)]
    [InlineData("0000", null)]
    [InlineData("2200", null)]
    public void SpotifyParseReleaseYear_ParsesValidYearsAndRejectsInvalid(string? raw, int? expected)
    {
        Assert.Equal(expected, SpotifyPlaylistApiClient.ParseReleaseYear(raw));
    }

    [Fact]
    public async Task HostUpNext_AndReleaseYear_AreHostOnly_AndTransitionThroughFinalRoundSummary()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        SelectedTrack t1 = new(
            Guid.Parse("11111111-1111-4111-8111-111111111111"),
            "First Song", "First Song", "Artist One", null, "local", "/media/1", 0, 30000, ReleaseYear: 2021);
        SelectedTrack t2 = new(
            Guid.Parse("22222222-2222-4222-8222-222222222222"),
            "Second Song", "Second Song", "Artist Two", null, "local", "/media/2", 0, 30000, ReleaseYear: 2023);

        (EngineTestHarness harness, FakeHubContext hub, _, _) = EngineTestHarness.CreateStrictHarness(fixture.DataSource, [t1, t2]);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(
                hostId,
                "Host",
                totalRounds: 2,
                connectionId: "conn-host",
                autoAdvance: false,
                summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                providerType: "local",
                externalPlaylistId: null,
                songsPerRound: 1,
                roundConfigs:
                [
                    new RoundConfigInputDto(1, "local", null, "Round 1", 1),
                    new RoundConfigInputDto(2, "local", null, "Round 2", 1)
                ]);

            string playerSid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, playerSid, null, "Alice", "conn-p1");

            // Hydrate queued track metadata (same path as Host opening queue / live console)
            await harness.RoundQueue.GetUpcomingQueueAsync(room.RoomCode, hostId, room.HostToken);

            // Populate queued track metadata for Round 2 so Up Next resolves cleanly in strict harness
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? preState));
            preState!.GetRoundPlan(1)!.QueuedTrackIds.Add(t1.TrackId);
            preState.GetRoundPlan(2)!.QueuedTrackIds.Add(t2.TrackId);
            preState.TrackMetadataById[t1.TrackId] = t1;
            preState.TrackMetadataById[t2.TrackId] = t2;

            // Start Round 1, Song 1
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            // Host snapshot has ReleaseYear & UpNext; Player/Stage snapshots MUST keep both null
            Assert.NotNull(state);
            RoomSyncSnapshotDto hostSnap = state.BuildSyncSnapshot(null, includeHostPlayback: true);
            RoomSyncSnapshotDto playerSnap = state.BuildSyncSnapshot(playerSid, includeHostPlayback: false);
            RoomSyncSnapshotDto stageSnap = state.BuildSyncSnapshot(null, includeHostPlayback: false);

            Assert.NotNull(hostSnap.HostActiveSong);
            Assert.NotNull(hostSnap.HostActiveSong!.ReleaseYear);
            Assert.NotNull(hostSnap.HostUpNextSong);
            Assert.True(hostSnap.HostUpNextSong!.IsNextRound);
            Assert.Equal(2, hostSnap.HostUpNextSong.GameRoundNumber);
            Assert.Equal(1, hostSnap.HostUpNextSong.SongNumber);

            Assert.Null(playerSnap.HostActiveSong);
            Assert.Null(playerSnap.HostUpNextSong);
            Assert.Null(stageSnap.HostActiveSong);
            Assert.Null(stageSnap.HostUpNextSong);

            // HostUpNextUpdated broadcast goes ONLY to :host
            RecordedBroadcast upNextBroadcast = hub.GetByMethod("HostUpNextUpdated")[^1];
            Assert.EndsWith(":host", upNextBroadcast.Target);

            // Finish Round 1 -> RoundSummary (still shows Round 2 Song 1 Up Next)
            Guid r1 = state.CurrentRound!.RoundId;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r1);
            await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r1);
            Assert.Equal(RoomStatus.RoundSummary, state.Status);
            Assert.NotNull(state.BuildHostUpNextSong());

            // Start Round 2 (final round) -> Up Next is null
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Assert.Null(state.BuildHostUpNextSong());

            // End Round 2 -> enters RoundSummary BEFORE Finished
            Guid r2 = state.CurrentRound!.RoundId;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, r2);
            await harness.Playback.SkipCurrentSongAsync(room.RoomCode, hostId, room.HostToken, r2);
            Assert.Equal(RoomStatus.RoundSummary, state.Status);

            // Advancing via FinishGame enters Finished and clears HostUpNextUpdated
            await harness.Grains.GetGrain<IRoomGrain>(room.RoomCode).FinishGameAsync(hostId, room.HostToken, allowAutoAdvance: false);
            Assert.Equal(RoomStatus.Finished, state.Status);
            Assert.Null(hub.GetByMethod("HostUpNextUpdated")[^1].Args[0]);
        }
    }
}
