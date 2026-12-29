using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Integration;

public sealed class RoomReplayIntegrationTests : ApiIntegrationTestBase
{
    [Fact]
    public async Task GetReplay_ValidatesRoomStatusAndAnonymousPrivacyRedaction_InMemory()
    {
        TestUserContext userContext = new()
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            DisplayName = "Integration Host"
        };

        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: userContext);
        using HttpClient anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://musically.test")
        });

        // 1. Missing and malformed room codes return 404
        HttpResponseMessage missingResp = await anonClient.GetAsync("/api/rooms/ZZZZ/replay");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);
        HttpResponseMessage malformedResp = await anonClient.GetAsync("/api/rooms/bad-code/replay");
        Assert.Equal(HttpStatusCode.NotFound, malformedResp.StatusCode);

        // 2. Host creates room and starts Round 1 while active -> replay returns 409 Conflict
        TaskCompletionSource<Guid> loadTrackTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using HubConnection hostConn = CreateHubConnection(factory);
        hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, _, _, _, _) => loadTrackTcs.TrySetResult(roundId));
        await hostConn.StartAsync();
        CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "Integration Host",
            2,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        HttpResponseMessage lobbyResp = await anonClient.GetAsync($"/api/rooms/{room.RoomCode}/replay");
        Assert.Equal(HttpStatusCode.Conflict, lobbyResp.StatusCode);

        userContext.IsAuthenticated = false;
        string guestSessionId = Guid.NewGuid().ToString("D");
        await using HubConnection guestConn = CreateHubConnection(factory);
        await guestConn.StartAsync();
        await guestConn.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionId, "Anon Guest");

        await using HubConnection stageConn = CreateHubConnection(factory);
        await stageConn.StartAsync();
        await stageConn.InvokeAsync("JoinRoomAsDisplay", room.RoomCode, room.DisplayToken!);

        userContext.IsAuthenticated = true;
        await hostConn.InvokeAsync("StartNextRound", room.RoomCode, room.HostToken);
        Guid round1Id = await loadTrackTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        HttpResponseMessage bufferingResp = await anonClient.GetAsync($"/api/rooms/{room.RoomCode}/replay");
        Assert.Equal(HttpStatusCode.Conflict, bufferingResp.StatusCode);

        await hostConn.InvokeAsync("ConfirmPlaybackStarted", room.RoomCode, room.HostToken, round1Id);
        HttpResponseMessage playingResp = await anonClient.GetAsync($"/api/rooms/{room.RoomCode}/replay");
        Assert.Equal(HttpStatusCode.Conflict, playingResp.StatusCode);

        await hostConn.InvokeAsync("SkipCurrentSong", room.RoomCode, room.HostToken, round1Id);
        HttpResponseMessage summaryResp = await anonClient.GetAsync($"/api/rooms/{room.RoomCode}/replay");
        Assert.Equal(HttpStatusCode.Conflict, summaryResp.StatusCode);

        // 3. Finish game -> immediate anonymous GET /api/rooms/{roomCode}/replay returns 200 OK
        await hostConn.InvokeAsync("FinishGame", room.RoomCode, room.HostToken);

        HttpResponseMessage finishedResp = await anonClient.GetAsync($"/api/rooms/{room.RoomCode}/replay");
        Assert.Equal(HttpStatusCode.OK, finishedResp.StatusCode);

        string rawJson = await finishedResp.Content.ReadAsStringAsync();
        GameTapeReplayDto? replay = JsonSerializer.Deserialize<GameTapeReplayDto>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(replay);
        Assert.Equal(room.RoomCode, replay!.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);
        Assert.Single(replay.Rounds);
        Assert.Single(replay.FinalLeaderboard);
        Assert.Equal("Anon Guest", replay.FinalLeaderboard[0].DisplayName);

        Assert.DoesNotContain(guestSessionId, rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(room.HostToken, rawJson, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.DisplayToken))
        {
            Assert.DoesNotContain(room.DisplayToken, rawJson, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("playbackUri", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("playerSessionId", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/media/", rawJson, StringComparison.OrdinalIgnoreCase);
    }
}

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresRoomReplayIntegrationTests(PostgresDatabaseFixture fixture) : ApiIntegrationTestBase, IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetReplay_PersistedToPostgres_WorksAnonymouslyAfterFreshServerRestart()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        Guid hostId = Guid.NewGuid();
        await SeedHostUserAndLocalTracksAsync(fixture.DataSource, hostId);

        TestUserContext userContext = new()
        {
            IsAuthenticated = true,
            UserId = hostId,
            DisplayName = "Pg Replay Host"
        };

        string roomCode;
        string hostToken;
        string? displayToken;
        string guestSessionId = Guid.NewGuid().ToString("D");

        // Boot first server instance backed by Postgres 17 + Flyway V11
        await using (WebApplicationFactory<Program> firstServer = CreatePostgresFactory(connectionString, userContext))
        {
            TaskCompletionSource<Guid> loadTrackTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using HubConnection hostConn = CreateHubConnection(firstServer);
            hostConn.On<Guid, string, string, int, int>("LoadTrack", (roundId, _, _, _, _) => loadTrackTcs.TrySetResult(roundId));
            await hostConn.StartAsync();
            CreateRoomResultDto room = await hostConn.InvokeAsync<CreateRoomResultDto>(
                "CreateGameRoom",
                "Pg Replay Host",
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
            displayToken = room.DisplayToken;

            userContext.IsAuthenticated = false;
            await using HubConnection guestConn = CreateHubConnection(firstServer);
            await guestConn.StartAsync();
            await guestConn.InvokeAsync("JoinRoomAsPlayer", roomCode, guestSessionId, "Pg Guest");

            await using HubConnection stageConn = CreateHubConnection(firstServer);
            await stageConn.StartAsync();
            await stageConn.InvokeAsync("JoinRoomAsDisplay", roomCode, displayToken!);

            userContext.IsAuthenticated = true;
            await hostConn.InvokeAsync("StartNextRound", roomCode, hostToken);
            Guid round1Id = await loadTrackTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using HttpClient activeClient = firstServer.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://musically.test") });
            HttpResponseMessage conflictResp = await activeClient.GetAsync($"/api/rooms/{roomCode}/replay");
            Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

            await hostConn.InvokeAsync("SkipCurrentSong", roomCode, hostToken, round1Id);
            await hostConn.InvokeAsync("FinishGame", roomCode, hostToken);
        }

        await using (NpgsqlConnection verifyConn = await fixture.DataSource.OpenConnectionAsync())
        {
            string? dbStatus = await verifyConn.QuerySingleOrDefaultAsync<string?>(
                "SELECT status FROM rooms WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            long dbEvents = await verifyConn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM room_events WHERE room_code = @RoomCode;",
                new { RoomCode = roomCode });
            Assert.Equal("Finished", dbStatus);
            Assert.True(dbEvents > 0);
        }

        // Boot a completely fresh server instance -> must load from Postgres room_events
        await using WebApplicationFactory<Program> restartedServer = CreatePostgresFactory(
            connectionString,
            new TestUserContext { IsAuthenticated = false });

        using HttpClient anonClient = restartedServer.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://musically.test")
        });

        HttpResponseMessage resp = await anonClient.GetAsync($"/api/rooms/{roomCode}/replay");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        string rawJson = await resp.Content.ReadAsStringAsync();
        GameTapeReplayDto? replay = await resp.Content.ReadFromJsonAsync<GameTapeReplayDto>();
        Assert.NotNull(replay);
        Assert.Equal(roomCode, replay!.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);
        Assert.Single(replay.Rounds);
        Assert.Single(replay.FinalLeaderboard);
        Assert.Equal("Pg Guest", replay.FinalLeaderboard[0].DisplayName);

        Assert.DoesNotContain(guestSessionId, rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(hostToken, rawJson, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(displayToken))
        {
            Assert.DoesNotContain(displayToken, rawJson, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("playbackUri", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("playerSessionId", rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pg-replay-host@musically.test", rawJson, StringComparison.OrdinalIgnoreCase);
    }

    private static WebApplicationFactory<Program> CreatePostgresFactory(
        string connectionString,
        TestUserContext userContext) =>
        CreateFactory(environmentName: "Staging", testUser: userContext)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("DBConnectionString", connectionString);
                builder.UseSetting("Cors:AllowedOrigins:0", "https://musically.test");
            });

    private static async Task SeedHostUserAndLocalTracksAsync(NpgsqlDataSource dataSource, Guid hostId)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            """
            INSERT INTO users (user_id, logto_subject, email, display_name, is_admin)
            VALUES (@HostId, @Subject, 'pg-replay-host@musically.test', 'Pg Replay Host', false)
            ON CONFLICT (user_id) DO NOTHING;

            INSERT INTO tracks (track_id, provider_type, external_track_id, raw_title, clean_title, artist_name, audio_url, start_offset_ms, duration_ms, is_active)
            VALUES
                (@Track1Id, 'local', 'pg-replay-1', 'Electric Horizon', 'Electric Horizon', 'Mirage Club', '/media/11111111-1111-4111-8111-111111111111.mp3', 0, 60000, true),
                (@Track2Id, 'local', 'pg-replay-2', 'Midnight Skyline', 'Midnight Skyline', 'Echo Parade', '/media/22222222-2222-4222-8222-222222222222.mp3', 0, 60000, true)
            ON CONFLICT (track_id) DO NOTHING;
            """,
            new
            {
                HostId = hostId,
                Subject = $"pg-replay-sub-{hostId:N}",
                Track1Id = Guid.NewGuid(),
                Track2Id = Guid.NewGuid()
            });
    }
}
