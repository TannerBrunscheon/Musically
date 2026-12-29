using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class GameHubSlice4Tests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SignalRHub_EndToEnd_RoundLifecycle_WorksOverWebSockets()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (fixture.DataSource is null || string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        TestUserContext userContext = new() { IsAuthenticated = true };
        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("DBConnectionString", connectionString);
                builder.ConfigureAppConfiguration((_, configBuilder) =>
                {
                    (int siloPort, int gatewayPort) = EngineTestHarness.AllocateOrleansPortPair();
                    configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Cors:AllowedOrigins:0"] = "https://musically.test",
                        ["Orleans:SiloPort"] = siloPort.ToString(),
                        ["Orleans:GatewayPort"] = gatewayPort.ToString(),
                        ["Orleans:ClusterId"] = $"hub4-{Guid.NewGuid():N}",
                        ["Orleans:ServiceId"] = "musically-hub4"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(userContext);
                    const string testScheme = "TestCookie";
                    services.AddAuthentication(options =>
                        {
                            options.DefaultScheme = testScheme;
                            options.DefaultAuthenticateScheme = testScheme;
                            options.DefaultChallengeScheme = testScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(testScheme, _ => { });
                });
            });

        // Seed test host user and a single known track so CreateGameRoom FK and player guesses succeed deterministically
        _ = Assert.IsType<PostgresRoundStore>(factory.Services.GetRequiredService<IRoundStore>());
        await using (NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await using NpgsqlCommand userCmd = new(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES (@UserId, @Sub, @Email, @DisplayName)
                ON CONFLICT (user_id) DO NOTHING;
                """,
                conn);
            userCmd.Parameters.AddWithValue("UserId", userContext.UserId);
            userCmd.Parameters.AddWithValue("Sub", $"hub4-{userContext.UserId:N}");
            userCmd.Parameters.AddWithValue("Email", $"hub4-{userContext.UserId:N}@musically.test");
            userCmd.Parameters.AddWithValue("DisplayName", $"Hub4_{userContext.UserId:N}"[..16]);
            await userCmd.ExecuteNonQueryAsync();

            // Clear LocalDemoTrackSeeder tracks so the single deterministic test track is always selected.
            await using NpgsqlCommand clearCmd = new("DELETE FROM tracks WHERE track_id <> '22222222-2222-4222-8222-222222222222';", conn);
            await clearCmd.ExecuteNonQueryAsync();
        }
        PostgresStoreBundle bundle = new(fixture.DataSource);
        await bundle.SeedTracksAsync(
        [
            new SelectedTrack(
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                "Golden Hour Drive (2024 Remaster)",
                "Golden Hour Drive",
                "The Neon Pines",
                null,
                "local",
                "/media/22222222-2222-4222-8222-222222222222",
                0,
                60000)
        ]);

        TaskCompletionSource<(Guid RoundId, string Provider, string Uri)> loadTrackTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string InitialTitleMask, string InitialArtistMask)> roundStartedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string Reason)> guessRejectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<(Guid RoundId, string Target, int Points, int TotalScore, int Rank, bool FullySolved)> acceptedGuesses = [];
        TaskCompletionSource<bool> bothSolvedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Guid> playerSolvedNotifTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(Guid RoundId, string Title, string Artist)> stageSummaryTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> gameEndedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool playerReceivedLoadTrack = false;

        await using HubConnection hostConn = EngineTestUtilities.CreateWsConnection(factory);
        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, provider, uri, _, _) =>
        {
            loadTrackTcs.TrySetResult((roundId, provider, uri));
        });
        hostConn.On<Guid, string, string, int, int, int, bool>("PlayerSolvedNotification", (playerId, _, _, _, _, _, _) =>
        {
            playerSolvedNotifTcs.TrySetResult(playerId);
        });

        await hostConn.StartAsync();
        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "DJ Test",
            5,
            1,
            "local",
            null,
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
        playerConn.On<Guid, int, int, string, string, int>("RoundStarted", (roundId, _, _, titleMask, artistMask, _) =>
        {
            roundStartedTcs.TrySetResult((roundId, titleMask, artistMask));
        });
        playerConn.On<Guid, string, int>("GuessRejected", (roundId, reason, _) =>
        {
            guessRejectedTcs.TrySetResult((roundId, reason));
        });
        playerConn.On<Guid, string, int, int, int, bool>("GuessAccepted", (roundId, target, points, total, rank, fullySolved) =>
        {
            lock (acceptedGuesses)
            {
                acceptedGuesses.Add((roundId, target, points, total, rank, fullySolved));
                if (fullySolved)
                {
                    bothSolvedTcs.TrySetResult(true);
                }
            }
        });
        playerConn.On<SummaryDetailsDto>("StageSummaryUpdated", summary =>
        {
            stageSummaryTcs.TrySetResult((summary.RoundId, summary.SongTitle, summary.SongArtist));
        });
        playerConn.On<int, IReadOnlyList<PlayerSummaryDto>>("GameEnded", (totalRounds, _) =>
        {
            gameEndedTcs.TrySetResult(totalRounds);
        });

        await playerConn.StartAsync();
        string playerSid = Guid.NewGuid().ToString("D");
        await playerConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, playerSid, "Guest Listener");

        await using HubConnection stageConn = EngineTestUtilities.CreateWsConnection(factory);
        await stageConn.StartAsync();
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        userContext.IsAuthenticated = true;
        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        (Guid roundId, string provider, string uri) = await loadTrackTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("local", provider);
        Assert.Equal("/media/22222222-2222-4222-8222-222222222222", uri);
        Assert.False(playerReceivedLoadTrack);

        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, roundId);
        (Guid startedRoundId, string titleMask, string artistMask) = await roundStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(roundId, startedRoundId);
        Assert.Equal("______ ____ _____", titleMask);
        Assert.Equal("___ ____ _____", artistMask);

        // Wrong guess then wait 1.05s cooldown then solve Artist first & Title second
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "Wrong Title");
        (_, string rejectReason) = await guessRejectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("WrongGuess", rejectReason);

        await Task.Delay(1100);
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "The Neon Pines");
        await playerConn.InvokeAsync("SubmitGuess", room.RoomCode, playerSid, roundId, "Golden Hour Drive");
        await bothSolvedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, acceptedGuesses.Count);
        Assert.Equal("artist", acceptedGuesses[0].Target);
        Assert.False(acceptedGuesses[0].FullySolved);
        Assert.Equal("title", acceptedGuesses[1].Target);
        Assert.True(acceptedGuesses[1].FullySolved);
        Assert.Equal(1, acceptedGuesses[1].Rank);

        Guid notifiedPublicId = await playerSolvedNotifTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(Guid.Parse(playerSid), notifiedPublicId);

        // Tick loop ends the round early within ~250ms because the only active player solved
        (Guid endedRoundId, string endedTitle, string endedArtist) = await stageSummaryTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(roundId, endedRoundId);
        Assert.Equal("Golden Hour Drive", endedTitle);
        Assert.Equal("The Neon Pines", endedArtist);

        await hostConn.InvokeAsync(
            "UpdateRoomOptions",
            room.RoomCode,
            room.HostToken,
            new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: true, SummaryDurationMs: 5000));
        await Assert.ThrowsAsync<HubException>(() =>
            playerConn.InvokeAsync(
                "UpdateRoomOptions",
                room.RoomCode,
                room.HostToken,
                new UpdateRoomOptionsInputDto(AutoAdvanceEnabled: false, SummaryDurationMs: 5000)));

        await hostConn.InvokeAsync("FinishGame", room.RoomCode, room.HostToken);
        int finishedRounds = await gameEndedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, finishedRounds);
    }
}
