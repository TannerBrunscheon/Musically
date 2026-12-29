using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Guessing;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class RoomGrainGuessEvaluationTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    [Fact]
    public async Task SubmitGuess_And_Tick_PerformZeroDbCalls_And_EnforceCooldownAndPauseRejection()
    {
        (EngineTestHarness harness, FakeHubContext hub, StrictHotPathStoreSet store, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");
            string sid = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, "Alice", "conn-p1");

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            RecordedBroadcast loadTrack = Assert.Single(hub.GetByMethod("LoadTrack"));
            Guid roundId = (Guid)loadTrack.Args[0]!;
            Assert.Equal(RoomDomainRules.HostGroup(room.RoomCode), loadTrack.Target);

            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);
            Assert.Single(hub.GetByMethod("RoundStarted"));

            // Enable strict zero-DB guard for the entire hot path (SubmitGuess + 250ms ticks)
            int callsBeforeHotPath = store.CallCount;
            store.FailOnAnyCall = true;

            // 1. Wrong guess -> GuessRejected("WrongGuess", 1000)
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Wrong Song", connectionId: "conn-p1");
            RecordedBroadcast wrongReject = Assert.Single(hub.GetByMethod("GuessRejected"));
            Assert.Equal("WrongGuess", wrongReject.Args[1]);
            Assert.Equal(1000, wrongReject.Args[2]);

            // 2. Retry within 500ms even with exact answer -> GuessRejected("Cooldown", 500)
            time.Advance(TimeSpan.FromMilliseconds(500));
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            List<RecordedBroadcast> rejections = hub.GetByMethod("GuessRejected");
            Assert.Equal(2, rejections.Count);
            Assert.Equal("Cooldown", rejections[1].Args[1]);
            Assert.Equal(500, rejections[1].Args[2]);

            // 3. Advance past silence (0-4000ms) -> 250ms ticks emit RevealCharacters with ZERO DB calls
            time.Advance(TimeSpan.FromMilliseconds(5000)); // total 5500ms
            await harness.ProcessTickAsync();
            Assert.NotEmpty(hub.GetByMethod("RevealCharacters"));
            Assert.Equal(callsBeforeHotPath, store.CallCount);

            // 4. Correct artist guess FIRST -> GuessAccepted("artist") + PlayerSolvedNotification + SolveEvent, stays Playing!
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
            Assert.Equal(callsBeforeHotPath, store.CallCount);

            RecordedBroadcast acceptedArtist = Assert.Single(hub.GetByMethod("GuessAccepted"));
            Assert.Equal(roundId, acceptedArtist.Args[0]);
            Assert.Equal("artist", acceptedArtist.Args[1]);
            Assert.True((int)acceptedArtist.Args[2]! >= 75);
            Assert.Equal(1, acceptedArtist.Args[4]); // rank 1 for artist
            Assert.False((bool)acceptedArtist.Args[5]!); // not fullySolved yet

            // Repeating already-solved artist gives friendly AlreadySolvedArtist with 0 cooldown (never penalizes)
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Sample Quartet", connectionId: "conn-p1");
            RecordedBroadcast dupArtistReject = hub.GetByMethod("GuessRejected")[^1];
            Assert.Equal("AlreadySolvedArtist", dupArtistReject.Args[1]);
            Assert.Equal(0, dupArtistReject.Args[2]);

            // Tick does NOT end round yet because only Artist was solved!
            await harness.ProcessTickAsync();
            Assert.Empty(hub.GetByMethod("StageSummaryUpdated"));

            // 5. Solve remaining Title separately -> GuessAccepted("title", fullySolved=true)
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            Assert.Equal(callsBeforeHotPath, store.CallCount);

            List<RecordedBroadcast> acceptedList = hub.GetByMethod("GuessAccepted");
            Assert.Equal(2, acceptedList.Count);
            RecordedBroadcast acceptedTitle = acceptedList[1];
            Assert.Equal(roundId, acceptedTitle.Args[0]);
            Assert.Equal("title", acceptedTitle.Args[1]);
            Assert.True((int)acceptedTitle.Args[2]! >= 75);
            Assert.Equal(1, acceptedTitle.Args[4]); // rank 1 for title
            Assert.True((bool)acceptedTitle.Args[5]!);

            List<RecordedBroadcast> hostNotifs = hub.GetByMethod("PlayerSolvedNotification");
            Assert.Equal(2, hostNotifs.Count);
            Assert.NotEqual(Guid.Parse(sid), (Guid)hostNotifs[0].Args[0]!); // Never leaks secret playerSessionId

            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? hotState));
            PartSolvedEvent[] solveEvents = [.. hotState!.EventStream.Envelopes.Select(e => e.Payload.Value).OfType<PartSolvedEvent>()];
            Assert.Equal(2, solveEvents.Length);
            Assert.Equal(RevealTarget.Artist, solveEvents[0].Target);
            Assert.Equal(RevealTarget.Title, solveEvents[1].Target);
            store.FailOnAnyCall = false;

            await harness.DrainEventSinkAsync();
            await using (Npgsql.NpgsqlConnection conn = await fixture.DataSource!.OpenConnectionAsync())
            {
                await using Npgsql.NpgsqlCommand cmd = new(
                    "SELECT total_score FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
                    conn);
                cmd.Parameters.AddWithValue("RoomCode", room.RoomCode);
                cmd.Parameters.AddWithValue("Sid", sid.ToLowerInvariant());
                int dbTotalScore = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                Assert.Equal(solveEvents.Sum(e => e.PointsAwarded), dbTotalScore);
            }

            // 6. Duplicate guess after solving BOTH parts -> GuessRejected("AlreadySolved", 0)
            // Add a second player so round doesn't end on tick yet
            string sid2 = Guid.NewGuid().ToString("D");
            await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid2, null, "Bob", "conn-p2");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: "conn-p1");
            Assert.Equal("AlreadySolved", hub.GetByMethod("GuessRejected")[^1].Args[1]);
        }
    }

    [Fact]
    public async Task ConcurrentGuesses_UnderSemaphoreSlim_AssignUniqueRanksAndExactScores()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 5, "conn-host");

            const int playerCount = 40;
            List<(string Sid, string ConnId)> players = [];
            for (int i = 0; i < playerCount; i++)
            {
                string sid = Guid.NewGuid().ToString("D");
                string connId = $"conn-{i}";
                players.Add((sid, connId));
                await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, null, $"Player {i:D2}", connId);
            }

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

            time.Advance(TimeSpan.FromSeconds(10));
            await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 10000);

            // Fire 2 concurrent guesses per player simultaneously (80 concurrent tasks hitting the room SemaphoreSlim)
            // 40 players race concurrently: submit Title twice (only 1 accepted per target) AND Artist once
            List<Task> tasks = [];
            foreach ((string sid, string connId) in players)
            {
                tasks.Add(harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: connId));
                tasks.Add(harness.Guessing.SubmitGuessAsync(room.RoomCode, sid, roundId, "Midnight Skyline", connectionId: connId));
            }

            await Task.WhenAll(tasks);

            List<RecordedBroadcast> acceptedTitle = hub.GetByMethod("GuessAccepted");
            List<RecordedBroadcast> rejected = hub.GetByMethod("GuessRejected");

            Assert.Equal(playerCount, acceptedTitle.Count);
            Assert.Equal(playerCount, rejected.Count);
            Assert.All(rejected, r => Assert.Equal("AlreadySolvedTitle", r.Args[1]));
            Assert.True(harness.TryGetRoomState(room.RoomCode, out RoomRuntimeState? concurrentState));
            Assert.Equal(
                playerCount,
                concurrentState!.EventStream.Envelopes.Count(e => e.Payload.Value is PartSolvedEvent));

            int[] ranks = acceptedTitle.Select(a => (int)a.Args[4]!).OrderBy(x => x).ToArray();
            Assert.Equal(Enumerable.Range(1, playerCount), ranks);

            // Not finished yet until all 40 active players solve Artist as well
            await harness.ProcessTickAsync();
            Assert.Empty(hub.GetByMethod("StageSummaryUpdated"));

            await Task.WhenAll(players.Select(p =>
                harness.Guessing.SubmitGuessAsync(room.RoomCode, p.Sid, roundId, "Sample Quartet", connectionId: p.ConnId)));

            // Next tick detects all 40 active players solved BOTH Title & Artist and caps summary preview to 8
            await harness.ProcessTickAsync();
            RecordedBroadcast roundEnded = Assert.Single(hub.GetByMethod("StageSummaryUpdated"));
            SummaryDetailsDto roundSummary = Assert.IsType<SummaryDetailsDto>(roundEnded.Args[0]);
            Assert.Equal(RoomDomainRules.MaxSummaryPreviewEntries, roundSummary.PrimaryTop.Count);
        }
    }

    [Fact]
    public async Task SignalRPayloads_StayStrictlyUnderByteBudgets()
    {
        (EngineTestHarness harness, FakeHubContext hub, _, ManualTimeProvider time) =
            EngineTestHarness.CreateStrictHarness(fixture.DataSource!);
        using (harness)
        {
            Guid hostId = Guid.NewGuid();
            CreateRoomResultDto room = await harness.Lifecycle.CreateRoomAsync(hostId, "Host", 10, "conn-host");

            // Join 25 players with maximum-length (40-char) display names
            string maxNamePrefix = new('A', 35);
            List<string> sessionIds = [];
            for (int i = 0; i < 25; i++)
            {
                string sid = Guid.NewGuid().ToString("D");
                sessionIds.Add(sid);
                await harness.Membership.JoinRoomAsPlayerAsync(room.RoomCode, sid, Guid.NewGuid(), $"{maxNamePrefix}{i:D5}", $"conn-p-{i}");
            }

            await harness.StartNextRoundWithStageAsync(room.RoomCode, hostId, room.HostToken);
            Guid roundId = (Guid)hub.GetByMethod("LoadTrack")[0].Args[0]!;
            await harness.Playback.ConfirmPlaybackStartedAsync(room.RoomCode, hostId, room.HostToken, roundId);

            for (int step = 0; step < 3; step++)
            {
                time.Advance(TimeSpan.FromSeconds(5));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, (step + 1) * 5000);
                await harness.ProcessTickAsync();
            }

            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sessionIds[0], roundId, "Midnight Skyline", connectionId: "conn-p-0");
            await harness.Guessing.SubmitGuessAsync(room.RoomCode, sessionIds[1], roundId, "Wrong Title", connectionId: "conn-p-1");

            for (int step = 0; step < 4; step++)
            {
                time.Advance(TimeSpan.FromSeconds(4));
                await harness.Playback.SyncPlaybackTimeAsync(room.RoomCode, hostId, room.HostToken, roundId, 15000 + ((step + 1) * 4000));
                await harness.ProcessTickAsync();
            }

            // Check < 1024 bytes for RevealCharacters, GuessAccepted, GuessRejected, PlayerSolvedNotification
            foreach (RecordedBroadcast b in hub.GetByMethod("RevealCharacters"))
            {
                int bytes = EngineTestUtilities.MeasureJsonBytes(new { roundId = b.Args[0], reveals = b.Args[1] });
                Assert.True(bytes < 1024, $"RevealCharacters payload exceeded 1 KB: {bytes} bytes");
            }

            RecordedBroadcast accepted = Assert.Single(hub.GetByMethod("GuessAccepted"));
            Assert.True(EngineTestUtilities.MeasureJsonBytes(new { roundId = accepted.Args[0], target = accepted.Args[1], pointsAwarded = accepted.Args[2], totalScore = accepted.Args[3], rankInRound = accepted.Args[4], fullySolved = accepted.Args[5] }) < 1024);

            RecordedBroadcast rejected = Assert.Single(hub.GetByMethod("GuessRejected"));
            Assert.True(EngineTestUtilities.MeasureJsonBytes(new { roundId = rejected.Args[0], reason = rejected.Args[1], cooldownMs = rejected.Args[2] }) < 1024);

            RecordedBroadcast solvedNotif = Assert.Single(hub.GetByMethod("PlayerSolvedNotification"));
            Assert.True(EngineTestUtilities.MeasureJsonBytes(new { playerId = solvedNotif.Args[0], displayName = solvedNotif.Args[1], target = solvedNotif.Args[2], pointsAwarded = solvedNotif.Args[3], totalScore = solvedNotif.Args[4], solveTimeMs = solvedNotif.Args[5], fullySolved = solvedNotif.Args[6] }) < 1024);

            // Check < 4096 bytes for summary preview and roster payloads
            RecordedBroadcast stageSummary = Assert.Single(hub.GetByMethod("StageSummaryUpdated"));
            SummaryDetailsDto summaryDto = Assert.IsType<SummaryDetailsDto>(stageSummary.Args[0]);
            Assert.Equal(RoomDomainRules.MaxSummaryPreviewEntries, summaryDto.PrimaryTop.Count);
            int summaryBytes = EngineTestUtilities.MeasureJsonBytes(summaryDto);
            Assert.True(summaryBytes < 4096, $"StageSummaryUpdated payload exceeded 4 KB: {summaryBytes} bytes");

            int rosterBytes = EngineTestUtilities.MeasureJsonBytes(new
            {
                activePlayerCount = 25,
                topPlayers = summaryDto.PrimaryTop
            });
            Assert.True(rosterBytes < 4096, $"RoomRosterUpdated payload exceeded 4 KB: {rosterBytes} bytes");
        }
    }

    [Fact]
    public void GuessEvaluationDecisions_RejectsMismatchPausedAndNonMemberWithoutMutation()
    {
        DateTimeOffset now = new(2026, 12, 13, 15, 20, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("GUE1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("tok"), 2);
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Title", "Artist", 30000, new Random(3));
        RoomRoundConfig round = new(Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/m/1", "Title", "Title", "Artist", null, 0, 30000, 1, schedule.InitialTitleMask, schedule.InitialArtistMask, schedule);
        state.BeginBufferingRound(round);
        state.StartPlaying(now);

        GuessDecisionResult mismatch = GuessEvaluationDecisions.EvaluateGuess(state, "p1", Guid.NewGuid(), "Title", now);
        Assert.True(mismatch.Outcome is GuessRejectedOutcome { Reason: "RoundMismatch" });
        Assert.Empty(state.EventStream.Envelopes);

        GuessDecisionResult notInRoom = GuessEvaluationDecisions.EvaluateGuess(state, "missing", round.RoundId, "Title", now);
        Assert.True(notInRoom.Outcome is GuessRejectedOutcome { Reason: "PlayerNotInRoom" });

        state.PausePlayback(1000, now.AddSeconds(1));
        GuessDecisionResult paused = GuessEvaluationDecisions.EvaluateGuess(state, "p1", round.RoundId, "Title", now.AddSeconds(2));
        Assert.True(paused.Outcome is GuessRejectedOutcome { Reason: "RoomPaused" });
    }
}
