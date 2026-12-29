using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Game.Playback;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomGrainPlaybackTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    [Fact]
    public async Task PauseAndResume_HandlesHostDisconnect3sGrace_Heartbeat6sGap_AndRejectsGuessesWhilePaused()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host-1");
            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Player One", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

            // Advance to 5000ms (with host heartbeat) so some reveals happen
            time.Advance(TimeSpan.FromSeconds(5));
            await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 5000);
            await harness.ProcessTickAsync();
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));
            string? maskBeforeDisconnect = state!.GetCurrentTitleMask();
            int revealedCountBeforePause = state.RevealedIndices.Count;
            Assert.True(revealedCountBeforePause > 0);

            // 1. Host disconnects -> reconnects within 2s (< 3s grace) -> stays Playing!
            await harness.Presence.HandleDisconnectAsync("conn-host-1");
            time.Advance(TimeSpan.FromSeconds(2));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Playing, state.Status);
            Assert.Empty(hub.GetByMethod("RoundPaused"));

            RoomSyncSnapshotDto rejoinedSnap = await harness.Membership.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-2");
            Assert.Equal(RoomStatus.Playing, rejoinedSnap.Status);
            Assert.Null(state.HostDisconnectedAtUtc);

            // 2. Host disconnects again and stays gone >= 3s -> auto-pauses with RoundPaused!
            await harness.Presence.HandleDisconnectAsync("conn-host-2");
            time.Advance(TimeSpan.FromSeconds(3));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Paused, state.Status);
            string? maskAtPause = state.GetCurrentTitleMask();
            int revealedCountAtPause = state.RevealedIndices.Count;
            RecordedBroadcast pausedMsg = Assert.Single(hub.GetByMethod("RoundPaused"));
            Assert.Equal(roundId, pausedMsg.Args[0]);
            int pausedAtElapsedMs = (int)pausedMsg.Args[1]!;
            Assert.Equal(10000, pausedAtElapsedMs);

            // 3. SubmitGuess while Paused MUST be rejected with "RoomPaused"
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            RecordedBroadcast pausedReject = Assert.Single(hub.GetByMethod("GuessRejected"));
            Assert.Equal("RoomPaused", pausedReject.Args[1]);
            Assert.DoesNotContain(state.EventStream.Envelopes, e => e.Payload.Value is PartSolvedEvent);

            // 4. Advance wall clock 12s while paused -> ResumePlayback accumulates PausedDurationMs and preserves mask!
            time.Advance(TimeSpan.FromSeconds(12));
            await harness.Membership.JoinRoomAsHostAsync(room.RoomCode, room.HostToken, hostId, "conn-host-3");
            await harness.Playback.ResumePlaybackAsync(room.RoomCode, hostId, room.HostToken, roundId, pausedAtElapsedMs);

            Assert.Equal(RoomStatus.Playing, state.Status);
            Assert.Equal(12000, state.PausedDurationMs);
            Assert.Equal(pausedAtElapsedMs, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
            Assert.Equal(revealedCountAtPause, state.RevealedIndices.Count);
            Assert.Equal(maskAtPause, state.GetCurrentTitleMask());
            Assert.NotNull(maskBeforeDisconnect);
            RecordedBroadcast resumedMsg = Assert.Single(hub.GetByMethod("RoundResumed"));
            Assert.Equal(roundId, resumedMsg.Args[0]);
            Assert.Equal(pausedAtElapsedMs, (int)resumedMsg.Args[1]!);

            // 5. Heartbeat gap > 6s without host disconnect also triggers RoundPaused
            time.Advance(TimeSpan.FromMilliseconds(6100));
            await harness.ProcessTickAsync();
            Assert.Equal(RoomStatus.Paused, state.Status);
            Assert.Equal(2, hub.GetByMethod("RoundPaused").Count);
        }
    }

    [Fact]
    public async Task DriftSync_IgnoresSub400ms_AppliesForwardAndBackwardOver400ms_AndDedupesRevealedIndices()
    {
        (EngineTestHarness harness, FakeHubContext hub, StrictHotPathStoreSet store, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? state));

            // 1. Within +/- 400ms -> DriftAdjustmentMs stays 0 and UpdatePlaybackOffsetAsync is NOT called
            time.Advance(TimeSpan.FromSeconds(5));
            int callsBeforeSync = store.CallCount;
            await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 5350);
            Assert.Equal(0, state!.DriftAdjustmentMs);
            Assert.Equal(callsBeforeSync, store.CallCount);

            // 2. Forward drift > 400ms (server 5000ms -> host audio 14000ms) -> jumps forward +9000ms without hot-path DB calls
            await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 14000);
            Assert.Equal(9000, state.DriftAdjustmentMs);
            Assert.Equal(14000, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
            Assert.Equal(callsBeforeSync, store.CallCount);

            await harness.ProcessTickAsync();
            List<(RevealTarget Target, int Index)> revealedAt14s = hub.GetByMethod("RevealCharacters")
                .SelectMany(b => (IReadOnlyList<CharRevealDto>)b.Args[1]!)
                .Select(r => (r.Target, r.Index))
                .ToList();
            Assert.NotEmpty(revealedAt14s);
            Assert.Equal(revealedAt14s.Count, revealedAt14s.Distinct().Count());
            int countAfter14s = revealedAt14s.Count;

            // 3. Backward drift > 400ms (server 14000ms -> host audio 8000ms) -> adjusts back to 8000ms
            await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 8000);
            Assert.Equal(8000, state.ComputeEffectiveElapsedMs(time.GetUtcNow()));
            Assert.Equal(countAfter14s, state.RevealedIndices.Count + state.RevealedArtistIndices.Count); // Never un-reveals

            // Advance from 8s back up to 14s in 250ms increments (with periodic 2s host heartbeats) -> ZERO duplicate RevealCharacters emitted!
            int broadcastCountBeforeRewindWalk = hub.GetByMethod("RevealCharacters").Count;
            for (int i = 0; i < 24; i++)
            {
                time.Advance(TimeSpan.FromMilliseconds(250));
                if ((i + 1) % 8 == 0)
                {
                    await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 8000 + ((i + 1) * 250));
                }

                await harness.ProcessTickAsync();
            }

            Assert.Equal(broadcastCountBeforeRewindWalk, hub.GetByMethod("RevealCharacters").Count);

            // Advance past 14s to 28s with periodic heartbeats -> only remaining unrevealed indices are emitted
            for (int s = 0; s < 7; s++)
            {
                time.Advance(TimeSpan.FromSeconds(2));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 16000 + (s * 2000));
                await harness.ProcessTickAsync();
            }

            List<(RevealTarget Target, int Index)> allEmittedPositions = hub.GetByMethod("RevealCharacters")
                .SelectMany(b => (IReadOnlyList<CharRevealDto>)b.Args[1]!)
                .Select(r => (r.Target, r.Index))
                .ToList();
            Assert.Equal(allEmittedPositions.Count, allEmittedPositions.Distinct().Count());
        }
    }

    [Fact]
    public async Task HostTransport_PausePlaybackAndSkipCurrentSong_TransitionsCleanly()
    {
        if (fixture.DataSource is null) return;
        ManualTimeProvider time = new(new DateTimeOffset(2026, 12, 6, 20, 10, 0, TimeSpan.Zero));
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(
        [
            new SelectedTrack(Guid.NewGuid(), "Transport Track 1", "Transport Track 1", "Transport Artist 1", null, "local", "/media/tp-1", 0, 60000),
            new SelectedTrack(Guid.NewGuid(), "Transport Track 2", "Transport Track 2", "Transport Artist 2", null, "local", "/media/tp-2", 0, 60000)
        ]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(hub, time, "node-transport");

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "DJ Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Guid song1RoundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);

        // Unauthorized host token or wrong host user rejected on Display Token & Transport RPCs
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Grains.GetGrain<IRoomGrain>(created.RoomCode)
                .GetOrRotateDisplayTokenAsync(Guid.NewGuid(), created.HostToken, forceRotate: false));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Playback.PausePlaybackAsync(created.RoomCode, hostId, "wrong-host-token", song1RoundId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, "wrong-host-token", song1RoundId));

        // Pause transitions Playing -> Paused and broadcasts RoundPaused to :host, :display, :players
        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Playback.PausePlaybackAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? state));
        Assert.Equal(RoomStatus.Paused, state!.Status);
        RecordedBroadcast paused = Assert.Single(hub.GetByMethod("RoundPaused"));
        Assert.Contains(RoomDomainRules.DisplayGroup(created.RoomCode), paused.Target);
        Assert.Contains(RoomDomainRules.PlayersGroup(created.RoomCode), paused.Target);

        // Pausing again while already paused throws
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            harness.Playback.PausePlaybackAsync(created.RoomCode, hostId, created.HostToken, song1RoundId));

        // Skip from Paused advances immediately to SongSummary (more songs remain in Round 1)
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, song1RoundId);
        Assert.Equal(RoomStatus.SongSummary, state.Status);
        Assert.Single(hub.GetByMethod("StageSummaryUpdated"));

        // Start Song 2 of Round 1 and skip directly from Buffering -> RoundSummary
        await harness.Flow.StartNextSongAsync(created.RoomCode, hostId, created.HostToken);
        Guid song2RoundId = (Guid)hub.GetByMethod("LoadTrack")[^1].Args[0]!;
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, song2RoundId);
        Assert.Equal(RoomStatus.RoundSummary, state.Status);
    }

    [Fact]
    public void PlaybackDecisions_ConfirmPauseSyncAndResume_ComputeTransitionsWithoutIo()
    {
        DateTimeOffset now = new(2026, 12, 13, 15, 10, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = new("PLY1", hostId, "Host", SecurityGuards.HashHostToken("tok"), 2);
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(2));
        RoomRoundConfig round = new(Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/m/1", "Title", "Title", "Artist", null, 0, 30000, 1, schedule.InitialTitleMask, schedule.InitialArtistMask, schedule);
        state.BeginBufferingRound(round);

        // Not playing yet -> Sync returns null without failing
        Assert.Null(PlaybackDecisions.DecideSyncPlaybackTime(state, hostId, "tok", round.RoundId, 0, now));

        ConfirmPlaybackDispatch confirm = PlaybackDecisions.DecideConfirmPlaybackStarted(state, hostId, "tok", round.RoundId, now);
        Assert.Equal(RoomStatus.Playing, state.Status);
        Assert.Equal(1, confirm.RoundNumber);

        PausePlaybackDispatch paused = PlaybackDecisions.DecidePausePlayback(state, hostId, "tok", round.RoundId, now.AddSeconds(6));
        Assert.Equal(RoomStatus.Paused, state.Status);
        Assert.Equal(6000, paused.ElapsedMs);

        ResumePlaybackDispatch resumed = PlaybackDecisions.DecideResumePlayback(state, hostId, "tok", round.RoundId, 6000, now.AddSeconds(10));
        Assert.Equal(RoomStatus.Playing, state.Status);
        Assert.Equal(4000, resumed.PausedDurationMs);
        Assert.Equal(6000, resumed.ElapsedMs);
    }
}
