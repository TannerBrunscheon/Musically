using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Contracts;
using Npgsql;

namespace Musically.Tests.Characterization;

public sealed class HostAdminAndStageCharacterizationTests(CharacterizationDatabaseFixture dbFixture)
    : IClassFixture<CharacterizationDatabaseFixture>
{
    [Fact]
    public async Task QueueEditorRpcs_MutateUpcomingSlotsAndPlaylistInLobby()
    {
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory();
        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "QueueHost");
        await using HubConnection _hostConn = hostConn;

        // Ensure only the 5 local demo tracks exist (clear any leftover tracks from prior tests).
        await using (NpgsqlConnection conn = await dbFixture.DataSource!.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "DELETE FROM round_results; DELETE FROM rounds; DELETE FROM tracks WHERE track_id::text NOT LIKE '00000000-0000-4000-8000-%';");
        }

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "QueueHost",
            2,
            2,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        RoomQueueDto initial = await hostConn.InvokeAsync<RoomQueueDto>("GetUpcomingQueue", room.RoomCode, room.HostToken);
        Assert.Equal(2, initial.Rounds.Count);
        Assert.Equal(2, initial.Rounds[0].Songs.Count);

        IReadOnlyList<PlaylistTrackOptionDto> options = await hostConn.InvokeAsync<IReadOnlyList<PlaylistTrackOptionDto>>(
            "SearchRoundPlaylistTracks",
            room.RoomCode,
            room.HostToken,
            1,
            null,
            25);
        // Round 1 pool is the 5 local demo tracks with 2 already queued -> 3 selectable options.
        Assert.Equal(3, options.Count);

        List<Guid> reversed = initial.Rounds[0].Songs.Select(s => s.TrackId).Reverse().ToList();
        RoomQueueDto reordered = await hostConn.InvokeAsync<RoomQueueDto>(
            "ReorderRoundQueue",
            room.RoomCode,
            room.HostToken,
            1,
            reversed);
        Assert.Equal(reversed[0], reordered.Rounds[0].Songs[0].TrackId);

        PlaylistTrackOptionDto spare = options.First(o => !o.AlreadyQueuedInRound);
        RoomQueueDto replaced = await hostConn.InvokeAsync<RoomQueueDto>(
            "ReplaceQueuedTrack",
            room.RoomCode,
            room.HostToken,
            1,
            1,
            spare.TrackId);
        Assert.Equal(spare.TrackId, replaced.Rounds[0].Songs[0].TrackId);

        IReadOnlyList<PlaylistTrackOptionDto> afterReplace = await hostConn.InvokeAsync<IReadOnlyList<PlaylistTrackOptionDto>>(
            "SearchRoundPlaylistTracks",
            room.RoomCode,
            room.HostToken,
            1,
            null,
            25);
        PlaylistTrackOptionDto secondSpare = afterReplace.First(o => !o.AlreadyQueuedInRound);

        RoomQueueDto added = await hostConn.InvokeAsync<RoomQueueDto>(
            "AddTrackToRoundQueue",
            room.RoomCode,
            room.HostToken,
            1,
            secondSpare.TrackId);
        Assert.Equal(3, added.Rounds[0].Songs.Count);

        RoomQueueDto removed = await hostConn.InvokeAsync<RoomQueueDto>(
            "RemoveQueuedTrack",
            room.RoomCode,
            room.HostToken,
            1,
            3);
        Assert.Equal(2, removed.Rounds[0].Songs.Count);

        RoomQueueDto resized = await hostConn.InvokeAsync<RoomQueueDto>(
            "SetRoundSongCount",
            room.RoomCode,
            room.HostToken,
            1,
            3);
        Assert.Equal(3, resized.Rounds[0].EffectiveSongsCount);

        RoomQueueDto shuffled = await hostConn.InvokeAsync<RoomQueueDto>(
            "ShuffleRoundQueue",
            room.RoomCode,
            room.HostToken,
            1);
        Assert.Equal(3, shuffled.Rounds[0].Songs.Count);

        RoomQueueDto playlistUpdated = await hostConn.InvokeAsync<RoomQueueDto>(
            "UpdateRoundPlaylist",
            room.RoomCode,
            room.HostToken,
            2,
            "local",
            null,
            "Round 2 Local Mix");
        Assert.Equal("Round 2 Local Mix", playlistUpdated.Rounds[1].PlaylistName);

        await RecordingHubClient.WaitUntilAsync(() => hostEvents.RoomQueueUpdates.Count >= 7);
    }

    [Fact]
    public async Task ModerationRpcs_AdjustScoresAndKickPlayerWithRejoinBlock()
    {
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory();
        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "ModHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "ModHost",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        string aliceSid = Guid.NewGuid().ToString("D");
        string bobSid = Guid.NewGuid().ToString("D");
        (HubConnection aliceConn, _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _aliceConn = aliceConn;
        (HubConnection bobConn, RecordingHubClient bobEvents) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _bobConn = bobConn;

        (HubConnection stageConn, _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn = stageConn;
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        await aliceConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, aliceSid, "Alice");
        await bobConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, bobSid, "Bob");

        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.HostSongMetadataUpdates.Count == 1);
        HostActiveSongDto activeSong = hostEvents.HostSongMetadataUpdates.Last();
        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, activeSong.RoundId);
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.RoundsStarted.Count == 1);

        ModerationRosterPageDto roster = await hostConn.InvokeAsync<ModerationRosterPageDto>(
            "GetModerationRoster",
            room.RoomCode,
            room.HostToken,
            null,
            1,
            20);
        Assert.Equal(2, roster.TotalCount);

        ModerationPlayerDto alice = roster.Players.Single(p => p.DisplayName == "Alice");
        ModerationPlayerDto bob = roster.Players.Single(p => p.DisplayName == "Bob");

        ModerationPlayerDto adjusted = await hostConn.InvokeAsync<ModerationPlayerDto>(
            "AdjustPlayerScore",
            room.RoomCode,
            room.HostToken,
            alice.PlayerId,
            1,
            250,
            "Characterization bonus");
        Assert.Equal(250, adjusted.TotalScore);
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.StandingsUpdates.Count >= 1);

        await hostConn.InvokeAsync("KickPlayer", room.RoomCode, room.HostToken, bob.PlayerId, "Removed for test");
        await RecordingHubClient.WaitUntilAsync(() => bobEvents.KickedEvents.Count == 1);
        Assert.Equal(room.RoomCode, bobEvents.KickedEvents.Last().RoomCode);

        ModerationRosterPageDto rosterAfterKick = await hostConn.InvokeAsync<ModerationRosterPageDto>(
            "GetModerationRoster",
            room.RoomCode,
            room.HostToken,
            null,
            1,
            20);
        Assert.Equal(1, rosterAfterKick.TotalCount);

        HubException rejoinEx = await Assert.ThrowsAsync<HubException>(() =>
            bobConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, bobSid, "BobRetry"));
        Assert.Contains("Removed from room", rejoinEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StageDisplayTokenRotation_RevokesOldStageAndAcceptsNewToken()
    {
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory();
        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, _) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "StageHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "StageHost",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);
        DisplayTokenResultDto tokenResult = await hostConn.InvokeAsync<DisplayTokenResultDto>("GetDisplayToken", room.RoomCode, room.HostToken);
        Assert.Equal(room.DisplayToken, tokenResult.DisplayToken);

        (HubConnection stageConn1, RecordingHubClient stageEvents1) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn1 = stageConn1;
        await stageConn1.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, tokenResult.DisplayToken);
        await RecordingHubClient.WaitUntilAsync(() => stageEvents1.FullStateSyncs.Count == 1);

        string guestSid = Guid.NewGuid().ToString("D");
        (HubConnection guestConn, _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _guestConn = guestConn;
        await guestConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSid, "StageViewerPlayer");

        RoomPlayersPageDto stagePage = await stageConn1.InvokeAsync<RoomPlayersPageDto>(
            "GetDisplayPlayersPage",
            room.RoomCode,
            tokenResult.DisplayToken,
            1,
            10);
        Assert.Equal(1, stagePage.TotalCount);

        // Rotate display token -> old stage receives DisplayTokenRevoked; new token joins cleanly
        DisplayTokenResultDto rotated = await hostConn.InvokeAsync<DisplayTokenResultDto>(
            "RegenerateDisplayToken",
            room.RoomCode,
            room.HostToken);
        Assert.NotEqual(tokenResult.DisplayToken, rotated.DisplayToken);
        await RecordingHubClient.WaitUntilAsync(() => stageEvents1.DisplayTokensRevoked.Count == 1);

        (HubConnection stageConn2, RecordingHubClient stageEvents2) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn2 = stageConn2;
        await stageConn2.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, rotated.DisplayToken);
        await RecordingHubClient.WaitUntilAsync(() => stageEvents2.FullStateSyncs.Count == 1);
    }

    [Fact]
    public async Task RoomOptions_LobbyAllowsLiveChangesAndLocksScoringAfterStart()
    {
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory();
        Guid hostUserId = Guid.NewGuid();
        (HubConnection hostConn, RecordingHubClient hostEvents) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "OptionsHost");
        await using HubConnection _hostConn = hostConn;

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "OptionsHost",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        // Lobby allows changing Game Rules + live options via UpdateRoomOptions.
        RoomOptionsDto lobbyOptions = await hostConn.InvokeAsync<RoomOptionsDto>(
            "UpdateRoomOptions",
            room.RoomCode,
            room.HostToken,
            new UpdateRoomOptionsInputDto(
                Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Relative),
                Pacing: new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.Off),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: 4000,
                ScoreboardRevealIntervalMs: 1000));
        Assert.Equal(ScoringMode.Relative, lobbyOptions.Scoring.ScoringMode);
        Assert.Equal(EndSongEarlyMode.Off, lobbyOptions.Pacing.EndSongEarlyMode);

        await hostConn.InvokeAsync(
            "UpdateRoomOptions",
            room.RoomCode,
            room.HostToken,
            new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 5000));
        await RecordingHubClient.WaitUntilAsync(() => hostEvents.RoomOptionsUpdates.Count >= 2);
        Assert.True(hostEvents.RoomOptionsUpdates.Last().AutoAdvanceEnabled);

        (HubConnection stageConn, _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _stageConn = stageConn;
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        // Once the game starts, Game Rules become locked.
        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        HubException lockedEx = await Assert.ThrowsAsync<HubException>(() =>
            hostConn.InvokeAsync<RoomOptionsDto>(
                "UpdateRoomOptions",
                room.RoomCode,
                room.HostToken,
                new UpdateRoomOptionsInputDto(Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Absolute))));
        Assert.Contains("Game rules", lockedEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HostAuthAndTokenRecovery_ProtectHostRpcsAndReissueToken()
    {
        await using WebApplicationFactory<Program> factory = CharacterizationHubFixture.CreateFactory();
        Guid hostUserId = Guid.NewGuid();

        (HubConnection anonConn, _) = await CharacterizationHubFixture.ConnectAsync(factory);
        await using HubConnection _anonConn = anonConn;
        await Assert.ThrowsAsync<HubException>(() =>
            anonConn.InvokeAsync<CreateRoomResultDto>(
                "CreateGameRoom",
                "Anon",
                2,
                1,
                "local",
                null,
                null,
                ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null));

        (HubConnection host1, _) = await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "AuthHost");
        CreateRoomResultDto created = await host1.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "AuthHost",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);
        await host1.DisposeAsync();

        (HubConnection host2, RecordingHubClient host2Events) =
            await CharacterizationHubFixture.ConnectAsync(factory, hostUserId, "AuthHost");
        await using HubConnection _host2 = host2;

        CreateRoomResultDto recovered = await host2.InvokeAsync<CreateRoomResultDto>("RecoverHostToken", created.RoomCode);
        Assert.Equal(created.RoomCode, recovered.RoomCode);
        Assert.NotEqual(created.HostToken, recovered.HostToken);
        await RecordingHubClient.WaitUntilAsync(() => host2Events.FullStateSyncs.Count == 1);

        // Old token rejected after recovery
        await Assert.ThrowsAsync<HubException>(() =>
            host2.InvokeAsync("JoinRoomAsHost", created.RoomCode, created.HostToken));
    }

    [Fact]
    public async Task PostgresCrashRecovery_RestoresActiveRoomAndScoresAcrossFactoryRestart()
    {
        if (dbFixture.DataSource is null || string.IsNullOrWhiteSpace(dbFixture.ScopedConnectionString))
        {
            return;
        }

        Guid hostUserId = Guid.NewGuid();
        await using (NpgsqlConnection seedConn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            await seedConn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@HostId, @Sub, @Email, 'CharCrashHost');
                """,
                new
                {
                    HostId = hostUserId,
                    Sub = $"char-crash-{hostUserId:N}",
                    Email = $"char-crash-{hostUserId:N}@musically.test"
                });
        }

        ManualTimeProvider time = new(DateTimeOffset.UtcNow);
        string roomCode;
        string hostToken;
        string playerSid = Guid.NewGuid().ToString("D");

        await using (WebApplicationFactory<Program> factoryA = CharacterizationHubFixture.CreateFactory(
            time,
            dbFixture.ScopedConnectionString,
            replicaId: "char-node-a"))
        {
            (HubConnection hostA, RecordingHubClient hostEventsA) =
                await CharacterizationHubFixture.ConnectAsync(factoryA, hostUserId, "CharCrashHost");
            await using HubConnection _hostA = hostA;

            CreateRoomResultDto room = await hostA.InvokeAsync<CreateRoomResultDto>(
                "CreateGameRoom",
                "CharCrashHost",
                2,
                1,
                "local",
                null,
                null,
                ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);
            roomCode = room.RoomCode;
            hostToken = room.HostToken;

            (HubConnection playerA, RecordingHubClient playerEventsA) =
                await CharacterizationHubFixture.ConnectAsync(factoryA);
            await using HubConnection _playerA = playerA;
            await playerA.InvokeAsync("JoinRoomAsPlayer", roomCode, playerSid, "CrashSurvivor");

            (HubConnection stageA, _) =
                await CharacterizationHubFixture.ConnectAsync(factoryA);
            await using HubConnection _stageA = stageA;
            await stageA.InvokeAsync("JoinRoomAsDisplay", roomCode, room.DisplayToken!);

            await hostA.InvokeAsync("StartNextRound", roomCode, hostToken);
            await RecordingHubClient.WaitUntilAsync(() => hostEventsA.HostSongMetadataUpdates.Count == 1);

            HostActiveSongDto song = hostEventsA.HostSongMetadataUpdates.Last();
            Guid roundId = song.RoundId;
            await hostA.InvokeAsync("ConfirmPlaybackStarted", roomCode, hostToken, roundId);
            await RecordingHubClient.WaitUntilAsync(() => playerEventsA.RoundsStarted.Count == 1);

            await playerA.InvokeAsync("SubmitGuess", roomCode, playerSid, roundId, song.CleanTitle);
            await RecordingHubClient.WaitUntilAsync(() => playerEventsA.GuessesAccepted.Count == 1);

            // Allow async solve sink batch (500ms) to flush before simulated process crash
            await Task.Delay(800);
        }

        await using (NpgsqlConnection staleConn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            await staleConn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = now() - interval '30 seconds' WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
        }

        await using WebApplicationFactory<Program> factoryB = CharacterizationHubFixture.CreateFactory(
            time,
            dbFixture.ScopedConnectionString,
            replicaId: "char-node-b");

        (HubConnection hostB, RecordingHubClient hostEventsB) =
            await CharacterizationHubFixture.ConnectAsync(factoryB, hostUserId, "CharCrashHost");
        await using HubConnection _hostB = hostB;

        // Wait for the startup recovery loop (~0-2s) to claim and reconstruct the room on Node B.
        // Re-join until a snapshot carries the active song, since the room becomes joinable a beat
        // before its CurrentRound is hydrated.
        await RecordingHubClient.WaitUntilAsync(() =>
        {
            try
            {
                hostB.InvokeAsync("JoinRoomAsHost", roomCode, hostToken).GetAwaiter().GetResult();
                return hostEventsB.FullStateSyncs.LastOrDefault()?.HostActiveSong is not null;
            }
            catch (HubException)
            {
                return false;
            }
        }, TimeSpan.FromSeconds(8));

        RoomSyncSnapshotDto recoveredHostSnapshot = hostEventsB.FullStateSyncs.Last();
        Assert.Equal(roomCode, recoveredHostSnapshot.RoomCode);
        Assert.Equal(1, recoveredHostSnapshot.GameRoundNumber);
        Assert.NotNull(recoveredHostSnapshot.HostActiveSong);

        (HubConnection playerB, RecordingHubClient playerEventsB) =
            await CharacterizationHubFixture.ConnectAsync(factoryB);
        await using HubConnection _playerB = playerB;
        await playerB.InvokeAsync("JoinRoomAsPlayer", roomCode, playerSid, "CrashSurvivor");
        await RecordingHubClient.WaitUntilAsync(() => playerEventsB.FullStateSyncs.Count == 1);

        RoomSyncSnapshotDto recoveredPlayerSnapshot = playerEventsB.FullStateSyncs.Last();
        Assert.True(recoveredPlayerSnapshot.HasSolvedTitle);
        Assert.True(recoveredPlayerSnapshot.CallerTotalScore >= 75);
    }
}
