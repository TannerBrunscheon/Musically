using System.Security.Claims;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests;

[Collection(nameof(RoundPersistenceCollection))]
public sealed class RoundPersistenceHostedServiceTests(RoundPersistenceDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task NullDataSource_RoundPersistenceHostedService_ActsAsNoOpSinkAndResolvesFromDi()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<RoundPersistenceHostedService>();
        services.AddSingleton<ISolveEventSink>(sp => sp.GetRequiredService<RoundPersistenceHostedService>());

        await using ServiceProvider provider = services.BuildServiceProvider();
        RoundPersistenceHostedService hosted = provider.GetRequiredService<RoundPersistenceHostedService>();
        ISolveEventSink sink = provider.GetRequiredService<ISolveEventSink>();

        Assert.Same(hosted, sink);

        await hosted.StartAsync(CancellationToken.None);

        RoundSolveEvent evt = new(
            Guid.NewGuid(),
            "  ab12  ",
            1,
            Guid.NewGuid().ToString("D").ToUpperInvariant(),
            null,
            "  Guest  ",
            2500,
            800,
            800,
            DateTimeOffset.UtcNow);

        Assert.True(sink.TryEnqueue(evt));
        await sink.EnqueueAsync(evt, CancellationToken.None);
        await sink.DrainAsync(CancellationToken.None);
        await hosted.DrainPendingAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);

        RoundSolveEvent normalized = evt.Normalized();
        Assert.Equal("AB12", normalized.RoomCode);
        Assert.Equal(evt.PlayerSessionId.ToLowerInvariant(), normalized.PlayerSessionId);
        Assert.Equal("Guest", normalized.DisplayName);

        NoOpSolveEventSink noOp = new();
        Assert.True(noOp.TryEnqueue(evt));
        await noOp.EnqueueAsync(evt, CancellationToken.None);
        await noOp.DrainAsync(CancellationToken.None);
    }

    [Fact]
    public async Task RoundPersistence_BatchesAt50ItemsImmediatelyAndIsIdempotent()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("Host50");
        Guid trackId = await fixture.InsertTrackAsync("Midnight Skyline (Radio Edit)", "Midnight Skyline", "Sample Quartet", "/media/m1", true);

        PostgresRoundStore roundStore = new(fixture.DataSource);
        StartedRoundRecord round1 = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "________ _______");
        Assert.Equal(trackId, round1.Track.TrackId);

        // Long interval proves flushing happened via the 50-item threshold, not the timer.
        using RoundPersistenceHostedService service = new(
            fixture.DataSource,
            NullLogger<RoundPersistenceHostedService>.Instance,
            TimeSpan.FromSeconds(30),
            batchSize: 50);

        await service.StartAsync(CancellationToken.None);

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        List<string> sessionIds = [];
        for (int i = 0; i < 49; i++)
        {
            string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
            sessionIds.Add(sid);
            await membership.JoinRoomAsPlayerAsync(roomCode, sid, null, $"Player {i}");
        }

        // Enqueue 48 distinct players + 1 player twice in the same batch (with ascending total score) = 50 items.
        string repeatSid = sessionIds[0];
        for (int i = 0; i < 49; i++)
        {
            int score = 500 + i;
            Assert.True(service.TryEnqueue(new RoundSolveEvent(
                round1.RoundId,
                roomCode,
                1,
                sessionIds[i].ToUpperInvariant(),
                null,
                $"Player {i}",
                1200 + i,
                score,
                score,
                DateTimeOffset.UtcNow)));
        }

        // 50th item triggers immediate batch flush! Also has higher AuthoritativeTotalScore for sessionIds[0].
        Assert.True(service.TryEnqueue(new RoundSolveEvent(
            round1.RoundId,
            roomCode,
            1,
            repeatSid,
            null,
            "Player 0",
            1200,
            500,
            1250,
            DateTimeOffset.UtcNow)));

        // Wait briefly for the immediate threshold flush (much less than the 30s timer).
        int persistedCount = 0;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            await using NpgsqlConnection pollConn = await fixture.DataSource.OpenConnectionAsync();
            persistedCount = await pollConn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*)::int FROM round_results WHERE round_id = @RoundId;",
                new { round1.RoundId });
            if (persistedCount == 49)
            {
                break;
            }

            await Task.Delay(50);
        }

        Assert.Equal(49, persistedCount);

        // Enqueue a stale lower total score and duplicate round result; verify idempotency and GREATEST().
        await service.EnqueueAsync(new RoundSolveEvent(
            round1.RoundId,
            roomCode,
            1,
            repeatSid,
            null,
            "Player 0",
            9000,
            150,
            300,
            DateTimeOffset.UtcNow));

        await service.DrainPendingAsync();

        await using NpgsqlConnection verifyConn = await fixture.DataSource.OpenConnectionAsync();
        int player0Score = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT total_score FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { RoomCode = roomCode, Sid = repeatSid });
        int player0Points = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT points_awarded FROM round_results WHERE round_id = @RoundId AND player_session_id = @Sid;",
            new { round1.RoundId, Sid = repeatSid });

        Assert.Equal(1250, player0Score);
        Assert.Equal(500, player0Points);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task RoundPersistence_FlushesOn500MsTimerAndDrainsRemainingOnStopAsync()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("HostTimer");
        _ = await fixture.InsertTrackAsync("Paper Lanterns", "Paper Lanterns", "glass & cedar", "/media/p1", true);

        PostgresRoundStore roundStore = new(fixture.DataSource);
        StartedRoundRecord round = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "_____ ________");

        using RoundPersistenceHostedService service = new(
            fixture.DataSource,
            NullLogger<RoundPersistenceHostedService>.Instance);

        await service.StartAsync(CancellationToken.None);

        // Enqueue 3 events (< 50 batch threshold); should flush on the 500ms timer.
        for (int i = 0; i < 3; i++)
        {
            string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
            Assert.True(service.TryEnqueue(new RoundSolveEvent(
                round.RoundId,
                roomCode,
                1,
                sid,
                null,
                $"TimerPlayer{i}",
                3000 + (i * 100),
                750,
                750,
                DateTimeOffset.UtcNow)));
        }

        int timerCount = 0;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            await using NpgsqlConnection pollConn = await fixture.DataSource.OpenConnectionAsync();
            timerCount = await pollConn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*)::int FROM round_results WHERE round_id = @RoundId;",
                new { round.RoundId });
            if (timerCount == 3)
            {
                break;
            }

            await Task.Delay(50);
        }

        Assert.Equal(3, timerCount);

        // Enqueue 4 more and immediately StopAsync() -> must drain all remaining events cleanly.
        for (int i = 0; i < 4; i++)
        {
            string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
            Assert.True(service.TryEnqueue(new RoundSolveEvent(
                round.RoundId,
                roomCode,
                1,
                sid,
                null,
                $"ShutdownPlayer{i}",
                4000 + i,
                600,
                600,
                DateTimeOffset.UtcNow)));
        }

        await service.StopAsync(CancellationToken.None);

        await using NpgsqlConnection verifyConn = await fixture.DataSource.OpenConnectionAsync();
        int totalResults = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM round_results WHERE round_id = @RoundId;",
            new { round.RoundId });
        int totalPlayers = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM room_players WHERE room_code = @RoomCode;",
            new { RoomCode = roomCode });

        Assert.Equal(7, totalResults);
        Assert.Equal(7, totalPlayers);
    }

    [Fact]
    public async Task RoundPersistence_PreservesClaimedUserIdWhenEventUserIdIsNull()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("HostClaim");
        _ = await fixture.InsertTrackAsync("Electric Harbor - Live", "Electric Harbor", "harborline", "/media/e1", true);

        UserSyncService userSync = new(fixture.DataSource, Options.Create(new AuthOptions()));
        UserRecord claimedUser = await userSync.UpsertUserFromPrincipalAsync(
            new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "guest-claimer-sub"),
                new Claim("email", "claimer@musically.test"),
                new Claim("email_verified", "true"),
                new Claim("name", "Claimed Player")
            ],
            "oidc")));

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(roomCode, guestSid, null, "Guest Before Claim");

        // Simulate POST /api/profile/claim-guest setting room_players.user_id while solve event had UserId = null.
        await using (NpgsqlConnection claimConn = await fixture.DataSource.OpenConnectionAsync())
        {
            await claimConn.ExecuteAsync(
                "UPDATE room_players SET user_id = @UserId WHERE room_code = @RoomCode AND player_session_id = @Sid;",
                new { claimedUser.UserId, RoomCode = roomCode, Sid = guestSid });
        }

        PostgresRoundStore roundStore = new(fixture.DataSource);
        StartedRoundRecord round = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "________ ______");

        using RoundPersistenceHostedService service = new(fixture.DataSource);
        await service.EnqueueAsync(new RoundSolveEvent(
            round.RoundId,
            roomCode,
            1,
            guestSid,
            null,
            "Guest Before Claim",
            2100,
            880,
            880,
            DateTimeOffset.UtcNow));

        // Also verify event with non-null UserId populates room_players.user_id when previously null.
        string signedInSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(roomCode, signedInSid, null, "Late Claim");
        await service.EnqueueAsync(new RoundSolveEvent(
            round.RoundId,
            roomCode,
            1,
            signedInSid,
            hostUserId,
            "Late Claim",
            2500,
            840,
            840,
            DateTimeOffset.UtcNow));

        await service.DrainPendingAsync();

        await using NpgsqlConnection verifyConn = await fixture.DataSource.OpenConnectionAsync();
        Guid? persistedGuestResultUserId = await verifyConn.ExecuteScalarAsync<Guid?>(
            "SELECT user_id FROM round_results WHERE round_id = @RoundId AND player_session_id = @Sid;",
            new { round.RoundId, Sid = guestSid });
        Guid? preservedRoomPlayerUserId = await verifyConn.ExecuteScalarAsync<Guid?>(
            "SELECT user_id FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { RoomCode = roomCode, Sid = guestSid });
        Guid? populatedRoomPlayerUserId = await verifyConn.ExecuteScalarAsync<Guid?>(
            "SELECT user_id FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
            new { RoomCode = roomCode, Sid = signedInSid });

        Assert.Equal(claimedUser.UserId, persistedGuestResultUserId);
        Assert.Equal(claimedUser.UserId, preservedRoomPlayerUserId);
        Assert.Equal(hostUserId, populatedRoomPlayerUserId);
    }

    [Fact]
    public async Task RoundPersistence_AllowsSeparateTitleAndArtistRowsForSamePlayerAndRound()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("Dual Host");
        Guid trackId = await fixture.InsertTrackAsync("Dual Song", "Dual Song", "Dual Artist", "/media/dual", isActive: true);
        PostgresRoundStore roundStore = new(fixture.DataSource);
        StartedRoundRecord started = await roundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "_");

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        string sid = Guid.NewGuid().ToString("D");
        await membership.JoinRoomAsPlayerAsync(roomCode, sid, null, "Dual Player", CancellationToken.None);

        RoundPersistenceHostedService service = new(
            fixture.DataSource,
            NullLogger<RoundPersistenceHostedService>.Instance,
            TimeSpan.FromMilliseconds(100),
            50);
        await service.StartAsync(CancellationToken.None);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await service.EnqueueAsync(new RoundSolveEvent(started.RoundId, roomCode, 1, sid, null, "Dual Player", 4000, 460, 460, now, "artist"));
        await service.EnqueueAsync(new RoundSolveEvent(started.RoundId, roomCode, 1, sid, null, "Dual Player", 7000, 440, 900, now.AddSeconds(3), "title"));
        // Duplicate title solve should be ignored cleanly without losing the artist row
        await service.EnqueueAsync(new RoundSolveEvent(started.RoundId, roomCode, 1, sid, null, "Dual Player", 9000, 100, 900, now.AddSeconds(5), "title"));

        await service.DrainPendingAsync();

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        int rowCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM round_results WHERE round_id = @RoundId AND player_session_id = @Sid;",
            new { started.RoundId, Sid = sid });
        int totalAwarded = await conn.ExecuteScalarAsync<int>(
            "SELECT COALESCE(SUM(points_awarded), 0)::int FROM round_results WHERE round_id = @RoundId AND player_session_id = @Sid;",
            new { started.RoundId, Sid = sid });

        Assert.Equal(2, rowCount);
        Assert.Equal(900, totalAwarded);
        _ = trackId;

        await service.StopAsync(CancellationToken.None);
    }
}
