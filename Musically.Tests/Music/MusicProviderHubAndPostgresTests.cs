using System.Net;
using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Gateways;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Music.Spotify;
using Musically.API.Persistence.Music.Catalog;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Music.Connections.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Music;

[Collection(MusicProvidersCollection.Name)]
public sealed class MusicProviderHubAndPostgresTests(MusicProvidersDatabaseFixture dbFixture) : IAsyncLifetime
{
    public Task InitializeAsync() => dbFixture.ResetTablesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GameHub_SupportsCustomMockProviderAndSpotifyWithoutHubOrTickChanges_AndHidesPlaybackFromPlayers()
    {
        TestUserContext userContext = new() { IsAuthenticated = true, UserId = Guid.NewGuid() };
        FakeSpotifyHttpHandler spotifyHandler = new();
        MockR2MusicProvider mockR2Provider = new();

        await using WebApplicationFactory<Program> factory = MusicProviderTestFactory.CreateFactory(
            userContext,
            spotifyHandler,
            extraProvider: mockR2Provider);

        await new PostgresStoreBundle(factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>())
            .SeedTracksAsync(
            [
                new SelectedTrack(
                    MockR2MusicProvider.Track1Id,
                    "Starlight Echoes (Radio Edit)",
                    "Starlight Echoes",
                    "The Analog Waves",
                    null,
                    "mock_r2",
                    $"https://r2.musically.test/signed/{MockR2MusicProvider.Track1Id:N}.mp3?sig=demo",
                    1500,
                    30000)
            ]);

        TaskCompletionSource<(Guid RoundId, string Provider, string Uri, int StartOffsetMs, int DurationMs)> mockLoadTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<RoomSyncSnapshotDto> playerSyncTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool playerReceivedLoadTrack = false;

        await using HubConnection hostConn = EngineTestUtilities.CreateWsConnection(factory);
        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, provider, uri, startOffsetMs, durationMs) =>
        {
            mockLoadTcs.TrySetResult((roundId, provider, uri, startOffsetMs, durationMs));
        });

        await hostConn.StartAsync();
        CreateRoomResultDto r2Room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "R2 Host",
            5,
            1,
            "mock_r2",
            "playlist-xyz",
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        userContext.IsAuthenticated = false;
        await using HubConnection playerConn = EngineTestUtilities.CreateWsConnection(factory);
        playerConn.On<Guid, string, string, int, int>("LoadTrack", (_, _, _, _, _) =>
        {
            playerReceivedLoadTrack = true;
        });
        playerConn.On<RoomSyncSnapshotDto>("FullStateSync", snap =>
        {
            playerSyncTcs.TrySetResult(snap);
        });

        await playerConn.StartAsync();
        string playerSid = Guid.NewGuid().ToString("D");
        await playerConn.InvokeAsync("JoinRoomAsPlayer", r2Room.RoomCode, playerSid, "Guest Listener");
        await playerSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await using HubConnection r2StageConn = EngineTestUtilities.CreateWsConnection(factory);
        await r2StageConn.StartAsync();
        await r2StageConn.InvokeAsync("JoinRoomAsDisplay", r2Room.RoomCode, r2Room.DisplayToken!);

        userContext.IsAuthenticated = true;
        await hostConn.InvokeAsync("StartNextRound", r2Room.RoomCode, r2Room.HostToken);
        (Guid r2RoundId, string r2Provider, string r2Uri, int r2StartOffset, int r2Duration) =
            await mockLoadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEqual(Guid.Empty, r2RoundId);
        Assert.Equal("mock_r2", r2Provider);
        Assert.Equal($"https://r2.musically.test/signed/{MockR2MusicProvider.Track1Id:N}.mp3?sig=demo", r2Uri);
        Assert.Equal(1500, r2StartOffset);
        Assert.Equal(30000, r2Duration);
        Assert.False(playerReceivedLoadTrack);

        TaskCompletionSource<RoomSyncSnapshotDto> playerRejoinSyncTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using HubConnection playerRejoinConn = EngineTestUtilities.CreateWsConnection(factory);
        playerRejoinConn.On<RoomSyncSnapshotDto>("FullStateSync", snap => playerRejoinSyncTcs.TrySetResult(snap));
        await playerRejoinConn.StartAsync();
        await playerRejoinConn.InvokeAsync("JoinRoomAsPlayer", r2Room.RoomCode, playerSid, "Guest Listener");
        RoomSyncSnapshotDto rejoinSnap = await playerRejoinSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(rejoinSnap.HostPlaybackProvider);
        Assert.Null(rejoinSnap.HostPlaybackUri);
        Assert.Null(rejoinSnap.HostStartOffsetMs);
        Assert.Null(rejoinSnap.HostLastKnownAudioOffsetMs);

        using HttpClient httpClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        });
        HttpResponseMessage connectResp = await httpClient.GetAsync("/api/music/spotify/connect?returnUrl=/host");
        string oauthState = QueryHelpers.ParseQuery(connectResp.Headers.Location!.Query)["state"].ToString();
        HttpResponseMessage cbResp = await httpClient.GetAsync($"/api/music/spotify/callback?code=ok&state={Uri.EscapeDataString(oauthState)}");
        Assert.Equal(HttpStatusCode.Redirect, cbResp.StatusCode);

        TaskCompletionSource<(string Provider, string Uri, int StartOffsetMs, int DurationMs)> spotifyLoadTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using HubConnection spotifyHostConn = EngineTestUtilities.CreateWsConnection(factory);
        spotifyHostConn.On<Guid, string, string, int, int>("LoadTrack", (_, provider, uri, startOffsetMs, durationMs) =>
        {
            spotifyLoadTcs.TrySetResult((provider, uri, startOffsetMs, durationMs));
        });
        await spotifyHostConn.StartAsync();
        await hostConn.InvokeAsync("FinishGame", r2Room.RoomCode, r2Room.HostToken);

        CreateRoomResultDto spRoom = await spotifyHostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "Spotify Host",
            5,
            1,
            "spotify",
            "pl_trivia_90s",
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);
        await using HubConnection spStageConn = EngineTestUtilities.CreateWsConnection(factory);
        await spStageConn.StartAsync();
        await spStageConn.InvokeAsync("JoinRoomAsDisplay", spRoom.RoomCode, spRoom.DisplayToken!);
        await spotifyHostConn.InvokeAsync("StartNextRound", spRoom.RoomCode, spRoom.HostToken);

        (string spProvider, string spUri, int spOffset, int spDuration) =
            await spotifyLoadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("spotify", spProvider);
        Assert.StartsWith("spotify:track:", spUri, StringComparison.Ordinal);
        Assert.True(spOffset >= 0);
        Assert.True(spDuration > 0);
    }

    [Fact]
    public async Task GameHub_CreateGameRoom_ShortPlaylistPerRound_CapsEffectiveSongsCountWithoutDuplicatingTracks()
    {
        TestUserContext userContext = new() { IsAuthenticated = true, UserId = Guid.NewGuid() };
        FakeSpotifyHttpHandler spotifyHandler = new();
        MockR2MusicProvider mockR2Provider = new();
        await using WebApplicationFactory<Program> factory = MusicProviderTestFactory.CreateFactory(
            userContext,
            spotifyHandler,
            extraProvider: mockR2Provider);

        await new PostgresStoreBundle(factory.Services.GetRequiredService<Npgsql.NpgsqlDataSource>())
            .SeedTracksAsync(
            [
                new SelectedTrack(
                    MockR2MusicProvider.Track1Id,
                    "Starlight Echoes (Radio Edit)",
                    "Starlight Echoes",
                    "The Analog Waves",
                    null,
                    "mock_r2",
                    $"https://r2.musically.test/signed/{MockR2MusicProvider.Track1Id:N}.mp3?sig=demo",
                    1500,
                    30000)
            ]);

        await using HubConnection hostConn = EngineTestUtilities.CreateWsConnection(factory);
        TaskCompletionSource<RoomSyncSnapshotDto> hostSyncTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hostConn.On<RoomSyncSnapshotDto>("FullStateSync", snap => hostSyncTcs.TrySetResult(snap));
        await hostConn.StartAsync();

        RoundConfigInputDto[] configs =
        [
            new(1, "local", null, "Demo Pack", 5),
            new(2, "mock_r2", "short-playlist", "Short R2 Pack", 5),
        ];

        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "HierarchyHost",
            2,
            5,
            "local",
            null,
            configs,
            ScoringMode.Relative,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        await hostConn.InvokeAsync("JoinRoomAsHost", room.RoomCode, room.HostToken);
        RoomSyncSnapshotDto snapshot = await hostSyncTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, snapshot.TotalRounds);
        Assert.Equal(5, snapshot.SongsPerRound);
        Assert.Equal(ScoringMode.Relative, snapshot.ScoringMode);
        Assert.NotNull(snapshot.RoundPlans);
        Assert.Equal(2, snapshot.RoundPlans!.Count);

        RoomRoundPlanDto r1Plan = snapshot.RoundPlans[0];
        RoomRoundPlanDto r2Plan = snapshot.RoundPlans[1];
        Assert.Equal("local", r1Plan.ProviderType);
        Assert.False(r1Plan.IsCappedToPlaylist);
        Assert.Equal(5, r1Plan.EffectiveSongsCount);

        Assert.Equal("mock_r2", r2Plan.ProviderType);
        Assert.Equal("Short R2 Pack", r2Plan.PlaylistName);
        Assert.Equal(5, r2Plan.ConfiguredSongsCount);
        Assert.True(r2Plan.EffectiveSongsCount < 5);
        Assert.True(r2Plan.IsCappedToPlaylist);

        RoomScoreboardsDto boards = await hostConn.InvokeAsync<RoomScoreboardsDto>("GetRoomScoreboards", room.RoomCode);
        Assert.Equal(room.RoomCode, boards.RoomCode);
        Assert.Empty(boards.PrimaryLeaderboard);
    }

    [Fact]
    public async Task Postgres17_LocalDemoSeeder_SpotifyEncryptionUpsert_CatalogCrud_AndRoomProviderSelection_WorkEndToEnd()
    {
        if (dbFixture.DataSource is null)
        {
            return;
        }

        PostgresTrackCatalogService catalogService = new(dbFixture.DataSource);
        LocalDemoTrackSeeder seeder = new(catalogService);
        await seeder.StartAsync(CancellationToken.None);
        await seeder.StartAsync(CancellationToken.None);

        IReadOnlyList<CatalogTrackRecord> seededLocal = await catalogService.ListTracksAsync("local", isActive: true);
        Assert.Equal(5, seededLocal.Count);

        UserSyncService userSync = new(dbFixture.DataSource, Options.Create(new AuthOptions()));
        UserRecord host = await userSync.UpsertUserFromPrincipalAsync(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "pg-spotify-host"),
                new Claim("email", "spotify-host@musically.test"),
                new Claim("email_verified", "true"),
                new Claim("name", "PG Host")
            ],
            "oidc")),
            CancellationToken.None);

        ServiceCollection dpServices = new();
        dpServices.AddLogging();
        dpServices.AddSingleton(dbFixture.DataSource);
        dpServices.AddDataProtection().SetApplicationName("MusicallyPgMusicTest").PersistKeysToPostgres(dpServices);
        await using ServiceProvider dpProvider = dpServices.BuildServiceProvider();
        IDataProtectionProvider dataProtection = dpProvider.GetRequiredService<IDataProtectionProvider>();

        FakeSpotifyHttpHandler spotifyHandler = new();
        using HttpClient spotifyHttp = new(spotifyHandler);
        PostgresMusicConnectionStore pgConnections = new(dbFixture.DataSource);
        SpotifyMusicProvider spotifyProvider = SpotifyMusicProvider.CreateWithHttpClient(
            spotifyHttp,
            Options.Create(new SpotifyOptions { ClientId = "pg-cid", ClientSecret = "pg-secret" }),
            dataProtection,
            pgConnections,
            catalogService);

        const string callbackUri = "http://127.0.0.1:8080/api/music/spotify/callback";
        SpotifyConnectRedirect connectRedirect = Assert.IsType<SpotifyConnectRedirect>(
            spotifyProvider.BeginConnect(host.UserId, "/host", callbackUri).Value);
        string state = QueryHelpers.ParseQuery(new Uri(connectRedirect.AuthorizationUrl).Query)["state"].ToString();
        SpotifyCallbackSuccess callbackSuccess = Assert.IsType<SpotifyCallbackSuccess>(
            (await spotifyProvider.CompleteCallbackAsync(host.UserId, "pg-code", state, null, callbackUri, connectRedirect.Nonce)).Value);
        Assert.Equal("/host", callbackSuccess.ReturnUrl);

        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            string? dbEncryptedToken = await conn.ExecuteScalarAsync<string>(
                "SELECT encrypted_refresh_token FROM user_music_connections WHERE user_id = @UserId AND provider_type = 'spotify';",
                new { host.UserId });
            Assert.False(string.IsNullOrWhiteSpace(dbEncryptedToken));
            Assert.NotEqual("sp-refresh-initial", dbEncryptedToken);

            IDataProtector protector = dataProtection.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose);
            Assert.Equal("sp-refresh-initial", protector.Unprotect(dbEncryptedToken));
        }

        PlaylistResolutionSuccess firstImport = Assert.IsType<PlaylistResolutionSuccess>(
            (await spotifyProvider.ResolvePlaylistTracksAsync(host.UserId, "pl_trivia_90s")).Value);
        PlaylistResolutionSuccess secondImport = Assert.IsType<PlaylistResolutionSuccess>(
            (await spotifyProvider.ResolvePlaylistTracksAsync(host.UserId, "pl_trivia_90s")).Value);

        Assert.Equal(2, firstImport.Tracks.Count);
        Assert.Equal(2, secondImport.Tracks.Count);
        Assert.Equal(
            firstImport.Tracks.Select(t => t.TrackId).OrderBy(id => id),
            secondImport.Tracks.Select(t => t.TrackId).OrderBy(id => id));

        IReadOnlyList<CatalogTrackRecord> spotifyTracks = await catalogService.ListTracksAsync("spotify");
        Assert.Equal(2, spotifyTracks.Count);
        Assert.All(spotifyTracks, t => Assert.Null(t.AudioUrl));

        CatalogTrackRecord decoyOtherPlaylistTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.CreateTrackAsync(new CreateTrackInput(
                "spotify",
                "spotify:track:decoy_other_playlist",
                "Decoy Other Playlist Track",
                "Decoy Other Playlist Track",
                "Other Band",
                null,
                null,
                0,
                30000,
                true))).Value);

        PostgresStoreBundle stores = new(dbFixture.DataSource);
        LocalDemoMusicProvider localProvider = new(catalogService);
        MusicProviderRegistry registry = new([localProvider, spotifyProvider]);
        FakeHubContext hub = new();
        using EngineTestHarness harness = stores.CreateHarness(
            hub,
            TimeProvider.System,
            "pg-music-node",
            registry);

        CreateRoomResultDto spRoom = await harness.Lifecycle.CreateRoomAsync(
            host.UserId,
            "PG Host",
            5,
            "conn-pg-host",
            providerType: "spotify",
            externalPlaylistId: "pl_trivia_90s");

        // Postgres room events are buffered in the async sink; flush RoomCreated/HostJoined before a cold silo hydrates.
        await harness.DrainEventSinkAsync();

        Guid[] expectedPlaylistIds = firstImport.Tracks.Select(t => t.TrackId).OrderBy(id => id).ToArray();

        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            RoomProviderDbRow roomRow = await conn.QuerySingleAsync<RoomProviderDbRow>(
                """
                SELECT
                    provider_type AS ProviderType,
                    external_playlist_id AS ExternalPlaylistId,
                    playlist_track_ids AS PlaylistTrackIds
                FROM rooms
                WHERE room_code = @RoomCode;
                """,
                new { spRoom.RoomCode });
            Assert.Equal("spotify", roomRow.ProviderType);
            Assert.Equal("pl_trivia_90s", roomRow.ExternalPlaylistId);
            Assert.NotNull(roomRow.PlaylistTrackIds);
            Assert.Equal(expectedPlaylistIds, roomRow.PlaylistTrackIds.OrderBy(id => id).ToArray());
        }

        using (EngineTestHarness coldHarness = stores.CreateHarness(
            hub,
            TimeProvider.System,
            "pg-cold-node",
            registry))
        {
            string coldPlayerSid = Guid.NewGuid().ToString("D");
            PlayerJoinResult coldPlayerJoin = await coldHarness.Membership.JoinRoomAsPlayerAsync(
                spRoom.RoomCode,
                coldPlayerSid,
                null,
                "Cold Player",
                "conn-cold-player");
            Assert.Null(coldPlayerJoin.Snapshot.HostPlaybackProvider);
            Assert.Null(coldPlayerJoin.Snapshot.HostPlaybackUri);

            (CreateRoomResultDto recoveredCreds, _) = await coldHarness.Membership.RecoverHostTokenAsync(
                spRoom.RoomCode,
                host.UserId,
                "conn-cold-host");
            spRoom = recoveredCreds;

            Assert.True(coldHarness.TryGetRoomState(spRoom.RoomCode, out RoomRuntimeState? coldState));
            Assert.NotNull(coldState);
            Assert.Equal("spotify", coldState.ProviderType);
            Assert.Equal("pl_trivia_90s", coldState.ExternalPlaylistId);
            Assert.NotNull(coldState.PlaylistTrackIds);
            Assert.Equal(expectedPlaylistIds, coldState.PlaylistTrackIds.OrderBy(id => id).ToArray());

            await coldHarness.StartNextRoundWithStageAsync(spRoom.RoomCode, host.UserId, spRoom.HostToken);
            Assert.NotNull(coldState.CurrentRound);
            Assert.Equal("spotify", coldState.CurrentRound.ProviderType);
            Assert.Contains(coldState.CurrentRound.TrackId, expectedPlaylistIds);
            Assert.NotEqual(decoyOtherPlaylistTrack.TrackId, coldState.CurrentRound.TrackId);
            Assert.Equal("spotify", Assert.Single(hub.GetByMethod("LoadTrack")).Args[1]);
            await coldHarness.DrainEventSinkAsync();
        }

        await using (NpgsqlConnection conn = await dbFixture.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                "UPDATE rooms SET heartbeat_utc = @Stale WHERE room_code = @RoomCode;",
                new { Stale = DateTime.UtcNow.AddSeconds(-15), spRoom.RoomCode });
        }

        using EngineTestHarness crashRecoveryHarness = stores.CreateHarness(
            hub,
            TimeProvider.System,
            "pg-crash-recovery-node",
            registry);

        await crashRecoveryHarness.Recovery.RecoverAbandonedRoomsAsync(includeOwnedOnStartup: true);
        Assert.True(crashRecoveryHarness.TryGetRoomState(spRoom.RoomCode, out RoomRuntimeState? runtimeState));
        Assert.NotNull(runtimeState?.CurrentRound);
        Assert.Equal("spotify", runtimeState.ProviderType);
        Assert.Equal("pl_trivia_90s", runtimeState.ExternalPlaylistId);
        Assert.NotNull(runtimeState.PlaylistTrackIds);
        Assert.Equal(expectedPlaylistIds, runtimeState.PlaylistTrackIds.OrderBy(id => id).ToArray());
        Assert.Equal("spotify", runtimeState.CurrentRound.ProviderType);
        Assert.StartsWith("spotify:track:", runtimeState.CurrentRound.PlaybackUri, StringComparison.Ordinal);

        CatalogTrackRecord createdTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.CreateTrackAsync(new CreateTrackInput(
                "local",
                null,
                "Paper Lanterns (Bonus Version)",
                null,
                "glass & cedar",
                null,
                "/media/custom-paper",
                0,
                30000,
                true))).Value);
        Assert.Equal("Paper Lanterns", createdTrack.CleanTitle);

        CatalogTrackRecord patchedTrack = Assert.IsType<CatalogTrackRecord>(
            (await catalogService.UpdateTrackAsync(createdTrack.TrackId, new UpdateTrackInput(IsActive: false))).Value);
        Assert.False(patchedTrack.IsActive);

        Assert.True(await catalogService.DeleteTrackAsync(createdTrack.TrackId) is DeletedTrackResult);
        Assert.True(await catalogService.DeleteTrackAsync(runtimeState.CurrentRound.TrackId) is TrackConflict);
    }

    private sealed class RoomProviderDbRow
    {
        public string ProviderType { get; init; } = string.Empty;
        public string? ExternalPlaylistId { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
    }
}
