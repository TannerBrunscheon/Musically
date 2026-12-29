using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Game.Tick;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomEventReplayTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task LiveVsReplay_FullMultiRoundGame_RelativeScoring_ExactStateParityAcrossAllEvents()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2021, 5, 10, 14, 0, 0, TimeSpan.Zero));
        SelectedTrack[] catalogTracks = CreateCatalogTracks(8);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalogTracks);
        MusicProviderRegistry providerRegistry = new([new LocalDemoMusicProvider(stores.TrackCatalog)]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-replay-rel",
            providerRegistry);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "Replay Host",
            totalRounds: 2,
            connectionId: "conn-host-1",
            autoAdvance: true,
            summaryDurationMs: 5000,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Relative,
            endSongEarlyEnabled: true,
            scoreboardRevealIntervalMs: 1000);

        // Rotate display token & connect Stage display
        DisplayTokenResultDto rotatedDisplay = await harness.Grains
            .GetGrain<IRoomGrain>(created.RoomCode)
            .GetOrRotateDisplayTokenAsync(hostId, created.HostToken, forceRotate: true);
        await harness.StageDisplay.JoinRoomAsDisplayAsync(created.RoomCode, rotatedDisplay.DisplayToken, "conn-stage-1");

        // Join 3 players (registered + guest + guest who later claims + gets kicked)
        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        string charlieSid = Guid.NewGuid().ToString("D");
        Guid aliceUserId = Guid.NewGuid();

        PlayerJoinResult aliceJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, aliceSid, null, "Alice", "conn-alice");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, bobSid, null, "Bob", "conn-bob");
        PlayerJoinResult charlieJoin = await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, charlieSid, Guid.NewGuid(), "Charlie", "conn-charlie");

        // Guest claim
        await harness.Membership.LinkClaimedPlayerSessionAsync(aliceSid, aliceUserId);

        // Update options in Lobby (toggle reveal interval & summary hold)
        await harness.Grains.GetGrain<IRoomGrain>(created.RoomCode).UpdateRoomOptionsAsync(
            hostId,
            created.HostToken,
            new UpdateRoomOptionsInputDto(SummaryDurationMs: 4000, ScoreboardRevealIntervalMs: 0));

        // Round 1 Song 1
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? liveState));
        Guid round1Song1Id = liveState!.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, round1Song1Id);

        // Reveal ticks + wrong guess cooldown (heartbeat at 4s then advance to 8s so reveals definitely trigger)
        time.Advance(TimeSpan.FromSeconds(4));
        await harness.Playback.SyncPlaybackTimeAsync(created.RoomCode, hostId, created.HostToken, round1Song1Id, audioCurrentTimeMs: 4_000);
        time.Advance(TimeSpan.FromSeconds(5));
        await harness.ProcessTickAsync();
        Assert.Contains(liveState.EventStream.Envelopes, e => e.Payload is CharRevealedEvent);
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, round1Song1Id, "definitely wrong title", connectionId: "conn-alice");

        // Pause + resume with drift > 400ms + explicit sync drift adjustment
        time.Advance(TimeSpan.FromSeconds(1));
        await harness.Playback.PausePlaybackAsync(created.RoomCode, hostId, created.HostToken, round1Song1Id);
        time.Advance(TimeSpan.FromSeconds(4));
        await harness.Playback.ResumePlaybackAsync(created.RoomCode, hostId, created.HostToken, round1Song1Id, audioCurrentTimeMs: 12_000);
        time.Advance(TimeSpan.FromSeconds(2));
        await harness.Playback.SyncPlaybackTimeAsync(created.RoomCode, hostId, created.HostToken, round1Song1Id, audioCurrentTimeMs: 16_500);

        // Charlie disconnects before end of song; Stage display also reconnects; Alice & Bob solve Title + Artist
        await harness.Presence.HandleDisconnectAsync("conn-charlie");
        await harness.Presence.HandleDisconnectAsync("conn-stage-1");
        time.Advance(TimeSpan.FromSeconds(2));
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, round1Song1Id, liveState.CurrentRound.CleanTitle, connectionId: "conn-alice");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, aliceSid, round1Song1Id, liveState.CurrentRound.ArtistName, connectionId: "conn-alice");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, bobSid, round1Song1Id, liveState.CurrentRound.CleanTitle, connectionId: "conn-bob");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, bobSid, round1Song1Id, liveState.CurrentRound.ArtistName, connectionId: "conn-bob");

        // EndSongEarly triggers SongSummary
        await harness.ProcessTickAsync();
        Assert.Equal(RoomStatus.SongSummary, liveState.Status);

        // Instant reveal mode (ScoreboardRevealIntervalMs == 0) completes reveal immediately on entering SongSummary
        Assert.True(liveState.ScoreboardRevealCompleted);

        // Host disconnects during summary -> Summary tick emits SummaryAutoAdvanceResetEvent, then host recovers token
        await harness.Presence.HandleDisconnectAsync("conn-host-1");
        time.Advance(TimeSpan.FromSeconds(5));
        await harness.ProcessTickAsync(); // Host absent -> defers and resets timer

        (CreateRoomResultDto recovered, _) = await harness.Membership.RecoverHostTokenAsync(created.RoomCode, hostId, "conn-host-2");
        time.Advance(TimeSpan.FromSeconds(10));
        await harness.ProcessTickAsync(); // Host present -> auto-advances to Round 1 Song 2 (emits SummaryAutoAdvanceStarted + RoundStarted)
        Assert.Equal(RoomStatus.Buffering, liveState.Status);
        Assert.Equal(2, liveState.CurrentSongNumber);

        // Kick Charlie while buffering Round 1 Song 2, then adjust Alice's score in Round 1
        await harness.RoomModeration.KickPlayerAsync(created.RoomCode, hostId, recovered.HostToken, charlieJoin.CallerPublicPlayerId, "AFK");
        await harness.RoomModeration.AdjustPlayerScoreAsync(created.RoomCode, hostId, recovered.HostToken, aliceJoin.CallerPublicPlayerId, 1, 150, "Bonus");

        // Confirm playback on Round 1 Song 2 and shrink Round 1 song count after SongSummary triggers auto RoundSummary
        Guid round1Song2Id = liveState.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, recovered.HostToken, round1Song2Id);
        time.Advance(TimeSpan.FromSeconds(5));
        await harness.Flow.CompleteScoreboardRevealAsync(created.RoomCode, hostId, recovered.HostToken); // no-op outside summary guard
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, recovered.HostToken, round1Song2Id);
        Assert.Equal(RoomStatus.RoundSummary, liveState.Status);

        // Queue operations on Round 2 while in RoundSummary (replace / reorder / set song count to 1 + shrink path in SongSummary later)
        await harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, recovered.HostToken, gameRoundNumber: 2, targetSongCount: 3);
        RoomQueueDto queueBeforeReorder = await harness.RoundQueue.ShuffleRoundQueueAsync(created.RoomCode, hostId, recovered.HostToken, gameRoundNumber: 2);
        List<Guid> round2Ids = queueBeforeReorder.Rounds.Single(r => r.GameRoundNumber == 2).Songs.Select(s => s.TrackId).ToList();
        round2Ids.Reverse();
        await harness.RoundQueue.ReorderRoundQueueAsync(created.RoomCode, hostId, recovered.HostToken, 2, round2Ids);

        // Play Round 2 Song 1 and test QueueShrunkSummaryCompleted on SongSummary -> Finished!
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, recovered.HostToken);
        Guid round2Song1Id = liveState.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, recovered.HostToken, round2Song1Id);
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, recovered.HostToken, round2Song1Id);
        Assert.Equal(RoomStatus.SongSummary, liveState.Status);

        await harness.RoundQueue.SetRoundSongCountAsync(created.RoomCode, hostId, recovered.HostToken, gameRoundNumber: 2, targetSongCount: 1);
        Assert.Equal(RoomStatus.Finished, liveState.Status);

        // Replay full stream from scratch and verify exact state parity + contiguous sequence numbers
        IReadOnlyList<RoomEventEnvelope> envelopes = liveState.EventStream.Envelopes;
        Assert.True(envelopes.Count >= 20);
        for (int i = 0; i < envelopes.Count; i++)
        {
            Assert.Equal(i + 1, envelopes[i].Seq);
            // Prefix replay never throws and reaches the same causal step
            RoomRuntimeState prefixState = RoomEventStream.Replay(envelopes.Take(i + 1));
            Assert.Equal(i + 1, prefixState.EventStream.LastSeq);
        }

        // Verify all timestamps reflect 2021 deterministic ManualTimeProvider (zero DateTimeOffset.UtcNow drift)
        RoomRuntimeState replayed = RoomEventStream.Replay(envelopes);
        Assert.Equal(2021, replayed.CreatedAtUtc.Year);
        AssertFullStateParity(liveState, replayed);
    }

    [Fact]
    public async Task LiveVsReplay_AbsoluteScoringAndPlaylistSwapAndManualFinish_ExactStateParity()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        ManualTimeProvider time = new(new DateTimeOffset(2026, 3, 15, 9, 30, 0, TimeSpan.Zero));
        SelectedTrack[] catalogTracks = CreateCatalogTracks(6);
        PostgresStoreBundle stores = new(fixture.DataSource);
        await stores.SeedTracksAsync(catalogTracks);
        MusicProviderRegistry providerRegistry = new([new LocalDemoMusicProvider(stores.TrackCatalog)]);
        FakeHubContext hub = new();

        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            time,
            "node-replay-abs",
            providerRegistry);

        Guid hostId = Guid.NewGuid();
        CreateRoomResultDto created = await harness.Lifecycle.CreateRoomAsync(
            hostId,
            "Abs Host",
            totalRounds: 2,
            connectionId: "conn-host",
            autoAdvance: false,
            summaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            providerType: "local",
            externalPlaylistId: null,
            songsPerRound: 2,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute);

        // Host playlist swap + replace + remove + add before Round 1 starts
        await harness.RoundQueue.UpdateRoundPlaylistAsync(created.RoomCode, hostId, created.HostToken, 2, "local", null, "Custom Pack");
        await harness.RoundQueue.RemoveQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2);
        Assert.True(harness.TryGetRoomState(created.RoomCode, out RoomRuntimeState? liveState));
        Guid poolTrack = liveState!.RoundPlans[0].PlaylistTrackIds!.First(id => !liveState.RoundPlans[0].QueuedTrackIds.Contains(id));
        await harness.RoundQueue.AddTrackToRoundQueueAsync(created.RoomCode, hostId, created.HostToken, 1, poolTrack);
        Guid replaceTrack = liveState.RoundPlans[0].PlaylistTrackIds!.First(id => !liveState.RoundPlans[0].QueuedTrackIds.Contains(id));
        await harness.RoundQueue.ReplaceQueuedTrackAsync(created.RoomCode, hostId, created.HostToken, 1, 2, replaceTrack);

        // Players join (two players so 1 solve doesn't auto-end the song before host disconnect auto-pause)
        string p1Sid = Guid.NewGuid().ToString("D");
        string p2Sid = Guid.NewGuid().ToString("D");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, p1Sid, Guid.NewGuid(), "Winner", "conn-p1");
        await harness.Membership.JoinRoomAsPlayerAsync(created.RoomCode, p2Sid, null, "Second", "conn-p2");

        // Play Round 1 Song 1, host disconnects mid-song so 250ms tick auto-pauses (HostOrDisplayDisconnected + PlaybackPaused)
        await harness.StartNextRoundWithStageAsync(created.RoomCode, hostId, created.HostToken);
        Guid round1Id = liveState.CurrentRound!.RoundId;
        await harness.Playback.ConfirmPlaybackStartedAsync(created.RoomCode, hostId, created.HostToken, round1Id);

        time.Advance(TimeSpan.FromSeconds(10));
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, p1Sid, round1Id, liveState.CurrentRound.CleanTitle, connectionId: "conn-p1");
        await harness.Guessing.SubmitGuessAsync(created.RoomCode, p1Sid, round1Id, liveState.CurrentRound.ArtistName, connectionId: "conn-p1");
        await harness.Presence.HandleDisconnectAsync("conn-host");
        time.Advance(TimeSpan.FromSeconds(4)); // > HostDisconnectGraceMs (3000ms) -> auto-pause
        await harness.ProcessTickAsync();
        Assert.Equal(RoomStatus.Paused, liveState.Status);

        // Host rejoins and completes song via skip -> SongSummary -> FinishGameAsync early
        await harness.Membership.JoinRoomAsHostAsync(created.RoomCode, created.HostToken, hostId, "conn-host-rejoin");
        await harness.Playback.SkipCurrentSongAsync(created.RoomCode, hostId, created.HostToken, round1Id);
        Assert.Equal(RoomStatus.SongSummary, liveState.Status);

        await harness.Flow.FinishGameAsync(created.RoomCode, hostId, created.HostToken);
        Assert.Equal(RoomStatus.Finished, liveState.Status);

        // Assert Absolute scoring + Pause + HostDisconnect + Manual Finish exact replay parity
        RoomRuntimeState replayed = RoomEventStream.Replay(liveState.EventStream.Envelopes);
        AssertFullStateParity(liveState, replayed);
        Assert.Contains(liveState.EventStream.Envelopes, e => e.Payload is RoundPlaylistUpdatedEvent);
        Assert.Contains(liveState.EventStream.Envelopes, e => e.Payload is HostOrDisplayDisconnectedEvent);
        Assert.Contains(liveState.EventStream.Envelopes, e => e.Payload is GameFinishedEvent);
    }

    [Fact]
    public void SummaryTickDecisions_ResetAutoAdvanceAfterFailure_RecordsResetEventConsistently()
    {
        DateTimeOffset createdUtc = new(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        SelectedTrack track = CreateCatalogTracks(1)[0];
        RoomRuntimeState live = new("FAIL01", Guid.NewGuid(), "Host", "hash", 2, 1, ScoringMode.Absolute, createdUtc);
        live.RecordAndApplyEvent(
            new RoomCreatedEvent(
                live.HostUserId,
                live.HostName,
                live.HostTokenHash,
                live.TotalRounds,
                1,
                new RoomOptionsDto(
                    new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                    new RevealRulesDto(),
                    new MatchingRulesDto(),
                    new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                    AutoAdvanceEnabled: true,
                    SummaryDurationMs: 5000,
                    ScoreboardRevealIntervalMs: 1000),
                null,
                null,
                "local",
                null,
                [track.TrackId],
                []),
            createdUtc);

        live.RecordAndApplyEvent(new RoundStartedEvent(Guid.NewGuid(), 1, 1, 1, track, 42), createdUtc.AddSeconds(1));
        live.RecordAndApplyEvent(new PlaybackStartedEvent(live.CurrentRound!.RoundId), createdUtc.AddSeconds(2));
        live.RecordAndApplyEvent(new RoundCompletedEvent(live.CurrentRound.RoundId, 1, 1, RoomStatus.RoundSummary), createdUtc.AddSeconds(10));
        live.RecordAndApplyEvent(new SummaryAutoAdvanceStartedEvent(), createdUtc.AddSeconds(16));
        Assert.True(live.IsAutoAdvancing);

        SummaryTickDecisions.ResetAutoAdvanceAfterFailure(live, createdUtc.AddSeconds(17));
        Assert.False(live.IsAutoAdvancing);
        Assert.Equal(createdUtc.AddSeconds(17), live.RoundSummaryEnteredAtUtc);

        RoomRuntimeState replayed = RoomEventStream.Replay(live.EventStream.Envelopes);
        AssertFullStateParity(live, replayed);
    }

    [Fact]
    public void Replay_ValidationGuards_RejectEmptyNonCreatedAndOutOfOrderEnvelopes()
    {
        Assert.Throws<ArgumentException>(() => RoomEventStream.Replay([]));

        RoomEventEnvelope nonCreated = new(
            1,
            "GUARD1",
            DateTimeOffset.UnixEpoch,
            RoomEventEnvelope.CurrentSchemaVersion,
            new DisplayJoinedEvent());
        Assert.Throws<InvalidOperationException>(() => RoomEventStream.Replay([nonCreated]));

        RoomEventEnvelope created = new(
            1,
            "GUARD2",
            DateTimeOffset.UnixEpoch,
            RoomEventEnvelope.CurrentSchemaVersion,
            new RoomCreatedEvent(
                Guid.NewGuid(),
                "Host",
                "hash",
                1,
                1,
                new RoomOptionsDto(
                    new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                    new RevealRulesDto(),
                    new MatchingRulesDto(),
                    new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                    AutoAdvanceEnabled: false,
                    SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
                    ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs),
                null,
                null,
                "local",
                null,
                null,
                []));

        RoomEventEnvelope duplicateSeq = new(
            1,
            "GUARD2",
            DateTimeOffset.UnixEpoch.AddSeconds(1),
            RoomEventEnvelope.CurrentSchemaVersion,
            new DisplayJoinedEvent());

        Assert.Throws<InvalidOperationException>(() => RoomEventStream.Replay([created, duplicateSeq]));
    }

    private static SelectedTrack[] CreateCatalogTracks(int count) =>
        Enumerable.Range(1, count)
            .Select(i => new SelectedTrack(
                Guid.NewGuid(),
                $"Replay Song {i} (Original)",
                $"Replay Song {i}",
                $"Replay Artist {i}",
                $"https://cdn.example.com/art/{i}.jpg",
                "local",
                $"/media/replay-{i}.mp3",
                0,
                60_000))
            .ToArray();

    private static void AssertFullStateParity(RoomRuntimeState live, RoomRuntimeState replayed)
    {
        Assert.Equal(live.RoomCode, replayed.RoomCode);
        Assert.Equal(live.HostUserId, replayed.HostUserId);
        Assert.Equal(live.HostName, replayed.HostName);
        Assert.Equal(live.HostTokenHash, replayed.HostTokenHash);
        Assert.Equal(live.DisplayTokenHash, replayed.DisplayTokenHash);
        Assert.Equal(live.TotalRounds, replayed.TotalRounds);
        Assert.Equal(live.SongsPerRound, replayed.SongsPerRound);
        Assert.Equal(live.ScoringMode, replayed.ScoringMode);
        Assert.Equal(live.ProviderType, replayed.ProviderType);
        Assert.Equal(live.ExternalPlaylistId, replayed.ExternalPlaylistId);
        Assert.Equal(live.CreatedAtUtc, replayed.CreatedAtUtc);

        Assert.Equal(live.Status, replayed.Status);
        Assert.Equal(live.CurrentRoundNumber, replayed.CurrentRoundNumber);
        Assert.Equal(live.CurrentGameRoundNumber, replayed.CurrentGameRoundNumber);
        Assert.Equal(live.CurrentSongNumber, replayed.CurrentSongNumber);
        Assert.Equal(live.CurrentRound?.RoundId, replayed.CurrentRound?.RoundId);
        Assert.Equal(live.GetCurrentTitleMask(), replayed.GetCurrentTitleMask());
        Assert.Equal(live.GetCurrentArtistMask(), replayed.GetCurrentArtistMask());

        Assert.Equal(live.StartedAtUtc, replayed.StartedAtUtc);
        Assert.Equal(live.PausedAtUtc, replayed.PausedAtUtc);
        Assert.Equal(live.PausedDurationMs, replayed.PausedDurationMs);
        Assert.Equal(live.DriftAdjustmentMs, replayed.DriftAdjustmentMs);
        Assert.Equal(live.LastKnownAudioOffsetMs, replayed.LastKnownAudioOffsetMs);
        Assert.Equal(live.LastHostHeartbeatUtc, replayed.LastHostHeartbeatUtc);
        Assert.Equal(live.HostDisconnectedAtUtc, replayed.HostDisconnectedAtUtc);
        Assert.Equal(live.RoundEndDispatched, replayed.RoundEndDispatched);
        Assert.Equal(live.IsStartingRound, replayed.IsStartingRound);

        Assert.Equal(live.AutoAdvanceEnabled, replayed.AutoAdvanceEnabled);
        Assert.Equal(live.SummaryDurationMs, replayed.SummaryDurationMs);
        Assert.Equal(live.EndSongEarlyEnabled, replayed.EndSongEarlyEnabled);
        Assert.Equal(live.ScoreboardRevealIntervalMs, replayed.ScoreboardRevealIntervalMs);
        Assert.Equal(live.RoundSummaryEnteredAtUtc, replayed.RoundSummaryEnteredAtUtc);
        Assert.Equal(live.ScoreboardRevealCompleted, replayed.ScoreboardRevealCompleted);
        Assert.Equal(live.ScoreboardRevealCompletedAtUtc, replayed.ScoreboardRevealCompletedAtUtc);
        Assert.Equal(live.IsAutoAdvancing, replayed.IsAutoAdvancing);

        Assert.Equal(live.RevealedIndices.OrderBy(i => i), replayed.RevealedIndices.OrderBy(i => i));
        Assert.Equal(live.RevealedArtistIndices.OrderBy(i => i), replayed.RevealedArtistIndices.OrderBy(i => i));
        Assert.Equal(live.KickedSessionIds.OrderBy(s => s, StringComparer.Ordinal), replayed.KickedSessionIds.OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(live.KickedUserIds.OrderBy(id => id), replayed.KickedUserIds.OrderBy(id => id));
        Assert.Equal(live.WrongGuessLastAttemptUtc.OrderBy(k => k.Key), replayed.WrongGuessLastAttemptUtc.OrderBy(k => k.Key));

        Assert.Equal(live.SolvedTitlePlayers.OrderBy(k => k.Key), replayed.SolvedTitlePlayers.OrderBy(k => k.Key));
        Assert.Equal(live.SolvedArtistPlayers.OrderBy(k => k.Key), replayed.SolvedArtistPlayers.OrderBy(k => k.Key));

        Assert.Equal(live.PlayersBySessionId.Count, replayed.PlayersBySessionId.Count);
        foreach ((string sid, RoomPlayerState livePlayer) in live.PlayersBySessionId)
        {
            Assert.True(replayed.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? replayedPlayer));
            Assert.Equal(livePlayer.PublicPlayerId, replayedPlayer!.PublicPlayerId);
            Assert.Equal(livePlayer.UserId, replayedPlayer.UserId);
            Assert.Equal(livePlayer.DisplayName, replayedPlayer.DisplayName);
            Assert.Equal(livePlayer.TotalScore, replayedPlayer.TotalScore);
            Assert.Equal(livePlayer.CurrentRoundScore, replayedPlayer.CurrentRoundScore);
            Assert.Equal(livePlayer.CurrentSongScore, replayedPlayer.CurrentSongScore);
            Assert.Equal(livePlayer.LastSongPoints, replayedPlayer.LastSongPoints);
            Assert.Equal(livePlayer.IsConnected, replayedPlayer.IsConnected);
            Assert.Equal(livePlayer.LastSeenUtc, replayedPlayer.LastSeenUtc);
            Assert.Equal(livePlayer.RoundScoresByRound.OrderBy(k => k.Key), replayedPlayer.RoundScoresByRound.OrderBy(k => k.Key));
        }

        Assert.Equal(live.RoundPlans.Count, replayed.RoundPlans.Count);
        for (int i = 0; i < live.RoundPlans.Count; i++)
        {
            RoomRoundPlanState livePlan = live.RoundPlans[i];
            RoomRoundPlanState replayedPlan = replayed.RoundPlans[i];
            Assert.Equal(livePlan.GameRoundNumber, replayedPlan.GameRoundNumber);
            Assert.Equal(livePlan.ProviderType, replayedPlan.ProviderType);
            Assert.Equal(livePlan.ExternalPlaylistId, replayedPlan.ExternalPlaylistId);
            Assert.Equal(livePlan.PlaylistName, replayedPlan.PlaylistName);
            Assert.Equal(livePlan.ConfiguredSongsCount, replayedPlan.ConfiguredSongsCount);
            Assert.Equal(livePlan.EffectiveSongsCount, replayedPlan.EffectiveSongsCount);
            Assert.Equal(livePlan.IsCappedToPlaylist, replayedPlan.IsCappedToPlaylist);
            Assert.Equal(livePlan.PlayedSongsCount, replayedPlan.PlayedSongsCount);
            Assert.Equal(livePlan.IsCompleted, replayedPlan.IsCompleted);
            Assert.Equal(livePlan.QueuedTrackIds, replayedPlan.QueuedTrackIds);
        }

        Assert.Equal(live.LastSummaryDetails?.SummaryKind, replayed.LastSummaryDetails?.SummaryKind);
        Assert.Equal(live.LastSummaryDetails?.PrimaryTop, replayed.LastSummaryDetails?.PrimaryTop);
        Assert.Equal(live.LastSummaryDetails?.SecondaryTop, replayed.LastSummaryDetails?.SecondaryTop);
    }
}
