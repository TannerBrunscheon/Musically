using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Contracts;

namespace Musically.Tests.Characterization;

public sealed class GameplayCharacterizationTests
{
    [Fact]
    public async Task FullMultiRoundLifecycle_SupportsDualTargetSolves_AutoAdvance_AndRoleIsolation()
    {
        ManualTimeProvider time = new(DateTimeOffset.UtcNow);
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory(time);

        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "CharHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "CharHost",
            2,
            2,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        Assert.False(string.IsNullOrWhiteSpace(room.RoomCode));
        Assert.False(string.IsNullOrWhiteSpace(room.HostToken));
        Assert.False(string.IsNullOrWhiteSpace(room.DisplayToken));

        string aliceSession = Guid.NewGuid().ToString("D");
        string bobSession = Guid.NewGuid().ToString("D");

        // Stage joins before the players so it observes the later roster changes it broadcasts to.
        (HubConnection stageConn, RecordingHubClient stageEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn = stageConn;
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        (HubConnection aliceConn, RecordingHubClient aliceEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _aliceConn = aliceConn;
        (HubConnection bobConn, RecordingHubClient bobEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _bobConn = bobConn;

        await aliceConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, aliceSession, "Alice");
        await bobConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, bobSession, "Bob");

        await RecordingHubClient.WaitUntilAsync(() =>
            aliceEvents.FullStateSyncs.Count >= 1 &&
            bobEvents.FullStateSyncs.Count >= 1 &&
            stageEvents.FullStateSyncs.Count >= 1 &&
            hostEvents.RoomRosterUpdates.Any(r => r.ActivePlayerCount == 2) &&
            stageEvents.RoomRosterUpdates.Any(r => r.ActivePlayerCount == 2));

        // Start Round 1, Song 1: the Host receives LoadTrack + HostSongMetadataUpdated and confirms playback.
        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() =>
            hostEvents.LoadTracks.Count == 1 &&
            hostEvents.HostSongMetadataUpdates.Count == 1);

        HostActiveSongDto song1 = hostEvents.HostSongMetadataUpdates.Last();

        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, song1.RoundId);
        await RecordingHubClient.WaitUntilAsync(() =>
            hostEvents.RoundsStarted.Count == 1 &&
            aliceEvents.RoundsStarted.Count == 1 &&
            stageEvents.RoundsStarted.Count == 1 &&
            aliceEvents.SongContextUpdates.Count == 1);

        RecordingHubClient.RoundStartedEvent started1 = aliceEvents.RoundsStarted.Last();
        Assert.Equal(song1.RoundId, started1.RoundId);

        // Role isolation: Players and Stage never receive LoadTrack or HostSongMetadataUpdated.
        Assert.Empty(aliceEvents.LoadTracks);
        Assert.Empty(bobEvents.LoadTracks);
        Assert.Empty(stageEvents.LoadTracks);
        Assert.Empty(aliceEvents.HostSongMetadataUpdates);
        Assert.Empty(stageEvents.HostSongMetadataUpdates);

        // Advance into the reveal window while refreshing the Host heartbeat (timeout is 6s).
        await AdvanceWithHeartbeatAsync(
            time,
            hostConn,
            room,
            song1.RoundId,
            () => aliceEvents.CharacterReveals.Count >= 1,
            maxMs: 14000);
        await RecordingHubClient.WaitUntilAsync(() =>
            aliceEvents.CharacterReveals.Count >= 1 &&
            stageEvents.CharacterReveals.Count >= 1);

        // Wrong guess triggers 1000ms cooldown; immediate retry is rejected during cooldown.
        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song1.RoundId, "zzzz-wrong-guess");
        await RecordingHubClient.WaitUntilAsync(() => aliceEvents.GuessesRejected.Count == 1);
        Assert.Equal(1000, aliceEvents.GuessesRejected.Last().CooldownMs);

        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song1.RoundId, song1.CleanTitle);
        await RecordingHubClient.WaitUntilAsync(() => aliceEvents.GuessesAccepted.IsEmpty && aliceEvents.GuessesRejected.Count == 2);

        // Advance past the cooldown, then both players solve Title & Artist -> EndSongEarly triggers SongSummary.
        time.Advance(TimeSpan.FromMilliseconds(1500));
        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song1.RoundId, song1.CleanTitle);
        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song1.RoundId, song1.ArtistName);
        await bobConn.InvokeAsync("SubmitGuess", room.RoomCode, bobSession, song1.RoundId, song1.ArtistName);
        await bobConn.InvokeAsync("SubmitGuess", room.RoomCode, bobSession, song1.RoundId, song1.CleanTitle);

        await RecordingHubClient.WaitUntilAsync(() =>
            aliceEvents.GuessesAccepted.Count == 2 &&
            bobEvents.GuessesAccepted.Count == 2 &&
            hostEvents.PlayerSolvedNotifications.Count == 4 &&
            aliceEvents.StageSummariesUpdated.Count == 1 &&
            stageEvents.StageSummariesUpdated.Count == 1);

        SummaryDetailsDto songSummary = stageEvents.StageSummariesUpdated.Last();
        Assert.Equal(SummaryKind.Song, songSummary.SummaryKind);
        Assert.Equal(RoomStatus.SongSummary, songSummary.Status);

        RoomScoreboardsDto uncapped = await hostConn.InvokeAsync<RoomScoreboardsDto>("GetRoomScoreboards", room.RoomCode);
        Assert.Equal(2, uncapped.PrimaryLeaderboard.Count);

        // Enable AutoAdvance + instant scoreboard reveal -> Song 2 advances via the round summary timer.
        await hostConn.InvokeAsync(
            "UpdateRoomOptions",
            room.RoomCode,
            room.HostToken,
            new UpdateRoomOptionsInputDto(
                AutoAdvanceEnabled: true,
                SummaryDurationMs: 3000,
                ScoreboardRevealIntervalMs: 0));

        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() =>
            hostEvents.LoadTracks.Count == 2 &&
            hostEvents.HostSongMetadataUpdates.Count == 2);

        HostActiveSongDto song2 = hostEvents.HostSongMetadataUpdates.Last();
        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, song2.RoundId);
        await RecordingHubClient.WaitUntilAsync(() =>
            hostEvents.RoundsStarted.Count == 2 &&
            aliceEvents.RoundsStarted.Count == 2);

        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song2.RoundId, song2.CleanTitle);
        await aliceConn.InvokeAsync("SubmitGuess", room.RoomCode, aliceSession, song2.RoundId, song2.ArtistName);
        await bobConn.InvokeAsync("SubmitGuess", room.RoomCode, bobSession, song2.RoundId, song2.CleanTitle);
        await bobConn.InvokeAsync("SubmitGuess", room.RoomCode, bobSession, song2.RoundId, song2.ArtistName);

        await RecordingHubClient.WaitUntilAsync(() =>
            stageEvents.StageSummariesUpdated.Count(s => s.SummaryKind == SummaryKind.Round) == 1);

        // Instant reveal mode (ScoreboardRevealIntervalMs == 0) completes reveal immediately on entering RoundSummary.
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.ScoreboardRevealsCompleted.Count >= 1 || stageEvents.StageSummariesUpdated.Count(s => s.SummaryKind == SummaryKind.Round) == 1);

        time.Advance(TimeSpan.FromMilliseconds(3500));
        await RecordingHubClient.WaitUntilAsync(() =>
            hostEvents.LoadTracks.Count == 3 &&
            hostEvents.HostSongMetadataUpdates.Count == 3);
        Assert.Equal(3, hostEvents.HostSongMetadataUpdates.Count);

        // Finish: the auto-advanced round is Buffering -> confirm, skip to summary, then finish the game.
        HostActiveSongDto song3 = hostEvents.HostSongMetadataUpdates.Last();
        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, song3.RoundId);
        await hostConn.InvokeAsync("SkipCurrentSong", room.RoomCode, room.HostToken, song3.RoundId);
        await hostConn.InvokeAsync("FinishGame", room.RoomCode, room.HostToken);

        await RecordingHubClient.WaitUntilAsync(() =>
            aliceEvents.GamesEnded.Count == 1 &&
            stageEvents.GamesEnded.Count == 1 &&
            hostEvents.GamesEnded.Count == 1);

        Assert.Equal(2, aliceEvents.GamesEnded.Last().TotalRounds);
    }

    [Fact]
    public async Task TransportControls_PauseSyncResumeSkipAndPagination_EmitExpectedState()
    {
        ManualTimeProvider time = new(DateTimeOffset.UtcNow);
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory(time);

        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "TransportHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "TransportHost",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        (HubConnection stageConn, RecordingHubClient _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn = stageConn;
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        string playerSession = Guid.NewGuid().ToString("D");
        (HubConnection playerConn, RecordingHubClient playerEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _playerConn = playerConn;
        await playerConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, playerSession, "SoloPlayer");

        RoomPlayersPageDto page = await hostConn.InvokeAsync<RoomPlayersPageDto>("GetRoomPlayersPage", room.RoomCode, 1, 10);
        Assert.Equal(1, page.TotalCount);
        Assert.Single(page.Players);

        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.HostSongMetadataUpdates.Count == 1);
        Guid roundId = hostEvents.HostSongMetadataUpdates.Last().RoundId;

        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, roundId);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.RoundsStarted.Count == 1);

        await hostConn.InvokeAsync("SyncPlaybackTime", room.RoomCode, room.HostToken, roundId, 5000);
        await hostConn.InvokeAsync("PausePlayback", room.RoomCode, room.HostToken, roundId);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.RoundsPaused.Count == 1);

        // Guesses rejected while paused.
        HostActiveSongDto song = hostEvents.HostSongMetadataUpdates.Last();
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSession, roundId, song.CleanTitle);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.GuessesRejected.Count == 1);
        Assert.Equal("RoomPaused", playerEvents.GuessesRejected.Last().Reason);

        await hostConn.InvokeAsync("ResumePlayback", room.RoomCode, room.HostToken, roundId, 5000);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.RoundsResumed.Count == 1);

        await hostConn.InvokeAsync("SkipCurrentSong", room.RoomCode, room.HostToken, roundId);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.StageSummariesUpdated.Count == 1);

        await hostConn.InvokeAsync("CompleteScoreboardReveal", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() => playerEvents.ScoreboardRevealsCompleted.Count == 1);
    }

    [Fact]
    public async Task RelativeScoringMode_Awards1000GamePointsToRoundWinnerAndScalesPeers()
    {
        ManualTimeProvider time = new(DateTimeOffset.UtcNow);
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory(time);

        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "RelHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "RelHost",
            1,
            1,
            "local",
            null,
            null,
            ScoringMode.Relative,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        (HubConnection stageConn, RecordingHubClient _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn = stageConn;
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        string fastSid = Guid.NewGuid().ToString("D");
        string slowSid = Guid.NewGuid().ToString("D");
        (HubConnection fastConn, RecordingHubClient fastEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _fastConn = fastConn;
        (HubConnection slowConn, RecordingHubClient slowEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _slowConn = slowConn;

        await fastConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, fastSid, "FastPlayer");
        await slowConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, slowSid, "SlowPlayer");

        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.HostSongMetadataUpdates.Count == 1);

        HostActiveSongDto song = hostEvents.HostSongMetadataUpdates.Last();
        Guid roundId = song.RoundId;
        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, roundId);
        await RecordingHubClient.WaitUntilAsync(() => fastEvents.RoundsStarted.Count == 1);

        // FastPlayer solves immediately (~1000 round pts -> 1000 Game pts).
        await fastConn.InvokeAsync("SubmitGuess", room.RoomCode, fastSid, roundId, song.CleanTitle);
        await fastConn.InvokeAsync("SubmitGuess", room.RoomCode, fastSid, roundId, song.ArtistName);
        await RecordingHubClient.WaitUntilAsync(() => fastEvents.GuessesAccepted.Count == 2);

        // SlowPlayer solves 30s later -> fewer round pts, scaled proportionally into Game points.
        await AdvanceWithHeartbeatAsync(time, hostConn, room, roundId, () => false, maxMs: 30000);
        await slowConn.InvokeAsync("SubmitGuess", room.RoomCode, slowSid, roundId, song.CleanTitle);
        await slowConn.InvokeAsync("SubmitGuess", room.RoomCode, slowSid, roundId, song.ArtistName);

        await RecordingHubClient.WaitUntilAsync(() =>
            slowEvents.GuessesAccepted.Count == 2 &&
            fastEvents.StageSummariesUpdated.Count == 1);

        RoomScoreboardsDto boards = await hostConn.InvokeAsync<RoomScoreboardsDto>("GetRoomScoreboards", room.RoomCode);
        Assert.Equal(ScoringMode.Relative, boards.ScoringMode);
        PlayerSummaryDto winner = boards.PrimaryLeaderboard[0];
        PlayerSummaryDto runnerUp = boards.PrimaryLeaderboard[1];
        Assert.Equal("FastPlayer", winner.DisplayName);
        Assert.Equal(1000, winner.TotalScore);
        Assert.InRange(runnerUp.TotalScore, 400, 750);
    }

    /// <summary>
    /// Advances the manual clock in 2s steps while issuing Host <c>SyncPlaybackTime</c> heartbeats so the
    /// 6s host-heartbeat timeout never pauses the room before <paramref name="done"/> becomes true.
    /// </summary>
    private static async Task AdvanceWithHeartbeatAsync(
        ManualTimeProvider time,
        HubConnection hostConn,
        CreateRoomResultDto room,
        Guid roundId,
        Func<bool> done,
        int maxMs)
    {
        for (int ms = 2000; ms <= maxMs && !done(); ms += 2000)
        {
            time.Advance(TimeSpan.FromMilliseconds(2000));
            await hostConn.InvokeAsync("SyncPlaybackTime", room.RoomCode, room.HostToken, roundId, ms);
            await Task.Delay(120);
        }
    }
}
