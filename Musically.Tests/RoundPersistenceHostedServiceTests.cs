using System.Security.Claims;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Rooms.Postgres;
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
    public async Task NullStores_RoomEventPersistenceHostedService_ActsAsNoOpSinkAndResolvesFromDi()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<RoomEventPersistenceHostedService>();
        services.AddSingleton<IRoomEventSink>(sp => sp.GetRequiredService<RoomEventPersistenceHostedService>());

        await using ServiceProvider provider = services.BuildServiceProvider();
        RoomEventPersistenceHostedService hosted = provider.GetRequiredService<RoomEventPersistenceHostedService>();
        IRoomEventSink sink = provider.GetRequiredService<IRoomEventSink>();

        Assert.Same(hosted, sink);

        await hosted.StartAsync(CancellationToken.None);

        RoomEventEnvelope envelope = new(
            Seq: 1,
            RoomCode: "  ab12  ",
            OccurredAtUtc: DateTimeOffset.UtcNow,
            SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
            Payload: new PartSolvedEvent(
                Guid.NewGuid(),
                1,
                Guid.NewGuid().ToString("D").ToUpperInvariant(),
                Guid.NewGuid(),
                null,
                "  Guest  ",
                RevealTarget.Title,
                2500,
                800,
                1));

        Assert.True(sink.TryEnqueueEvent(
            envelope,
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 800, DisplayName: "  Guest  ")));
        await sink.DrainAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task EventProjector_BatchesAt50ItemsImmediatelyAndIsIdempotent()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("Host50");
        Guid trackId = await fixture.InsertTrackAsync("Midnight Skyline (Radio Edit)", "Midnight Skyline", "Sample Quartet", "/media/m1", true);

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        StartedRoundRecord round1 = await pgStores.RoundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "________ _______");
        Assert.Equal(trackId, round1.Track.TrackId);

        // Long interval proves flushing happened via the 50-item threshold, not the timer.
        using RoomEventPersistenceHostedService service = new(
            pgStores.RoomEvents,
            pgStores.Projector,
            NullLogger<RoomEventPersistenceHostedService>.Instance,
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

        long seq = 1;
        string repeatSid = sessionIds[0];
        for (int i = 0; i < 49; i++)
        {
            int score = 500 + i;
            Assert.True(service.TryEnqueueEvent(
                new RoomEventEnvelope(
                    Seq: seq++,
                    RoomCode: roomCode,
                    OccurredAtUtc: DateTimeOffset.UtcNow,
                    SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                    Payload: new PartSolvedEvent(
                        round1.RoundId,
                        1,
                        sessionIds[i].ToUpperInvariant(),
                        Guid.NewGuid(),
                        null,
                        $"Player {i}",
                        RevealTarget.Title,
                        1200 + i,
                        score,
                        i + 1)),
                new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: score, DisplayName: $"Player {i}")));
        }

        // 50th item triggers immediate batch flush! Also has higher AuthoritativeTotalScore for sessionIds[0].
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: seq++,
                RoomCode: roomCode,
                OccurredAtUtc: DateTimeOffset.UtcNow,
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(
                    round1.RoundId,
                    1,
                    repeatSid,
                    Guid.NewGuid(),
                    null,
                    "Player 0",
                    RevealTarget.Title,
                    1200,
                    500,
                    1)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 1250, DisplayName: "Player 0")));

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
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: seq++,
                RoomCode: roomCode,
                OccurredAtUtc: DateTimeOffset.UtcNow,
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(
                    round1.RoundId,
                    1,
                    repeatSid,
                    Guid.NewGuid(),
                    null,
                    "Player 0",
                    RevealTarget.Title,
                    9000,
                    150,
                    2)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 300, DisplayName: "Player 0")));

        await service.DrainAsync();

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
    public async Task EventProjector_FlushesOnTimerAndDrainsRemainingOnStopAsync()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("HostTimer");
        _ = await fixture.InsertTrackAsync("Paper Lanterns", "Paper Lanterns", "glass & cedar", "/media/p1", true);

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        StartedRoundRecord round = await pgStores.RoundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "_____ ________");

        using RoomEventPersistenceHostedService service = new(
            pgStores.RoomEvents,
            pgStores.Projector,
            NullLogger<RoomEventPersistenceHostedService>.Instance);

        await service.StartAsync(CancellationToken.None);

        long seq = 1;
        for (int i = 0; i < 3; i++)
        {
            string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
            Assert.True(service.TryEnqueueEvent(
                new RoomEventEnvelope(
                    Seq: seq++,
                    RoomCode: roomCode,
                    OccurredAtUtc: DateTimeOffset.UtcNow,
                    SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                    Payload: new PartSolvedEvent(
                        round.RoundId,
                        1,
                        sid,
                        Guid.NewGuid(),
                        null,
                        $"TimerPlayer{i}",
                        RevealTarget.Title,
                        3000 + (i * 100),
                        750,
                        i + 1)),
                new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 750, DisplayName: $"TimerPlayer{i}")));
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
            Assert.True(service.TryEnqueueEvent(
                new RoomEventEnvelope(
                    Seq: seq++,
                    RoomCode: roomCode,
                    OccurredAtUtc: DateTimeOffset.UtcNow,
                    SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                    Payload: new PartSolvedEvent(
                        round.RoundId,
                        1,
                        sid,
                        Guid.NewGuid(),
                        null,
                        $"ShutdownPlayer{i}",
                        RevealTarget.Title,
                        4000 + i,
                        600,
                        4 + i)),
                new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 600, DisplayName: $"ShutdownPlayer{i}")));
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
    public async Task EventProjector_PreservesClaimedUserIdWhenEventUserIdIsNull()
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

        await using (NpgsqlConnection claimConn = await fixture.DataSource.OpenConnectionAsync())
        {
            await claimConn.ExecuteAsync(
                "UPDATE room_players SET user_id = @UserId WHERE room_code = @RoomCode AND player_session_id = @Sid;",
                new { claimedUser.UserId, RoomCode = roomCode, Sid = guestSid });
        }

        PostgresStoreBundle pgStores = new(fixture.DataSource);
        StartedRoundRecord round = await pgStores.RoundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "________ ______");

        using RoomEventPersistenceHostedService service = new(pgStores.RoomEvents, pgStores.Projector);
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 1,
                RoomCode: roomCode,
                OccurredAtUtc: DateTimeOffset.UtcNow,
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(
                    round.RoundId,
                    1,
                    guestSid,
                    Guid.NewGuid(),
                    null,
                    "Guest Before Claim",
                    RevealTarget.Title,
                    2100,
                    880,
                    1)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 880, DisplayName: "Guest Before Claim")));

        string signedInSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
        await membership.JoinRoomAsPlayerAsync(roomCode, signedInSid, null, "Late Claim");
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 2,
                RoomCode: roomCode,
                OccurredAtUtc: DateTimeOffset.UtcNow,
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(
                    round.RoundId,
                    1,
                    signedInSid,
                    Guid.NewGuid(),
                    hostUserId,
                    "Late Claim",
                    RevealTarget.Title,
                    2500,
                    840,
                    2)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 840, DisplayName: "Late Claim")));

        await service.DrainAsync();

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
    public async Task EventProjector_AllowsSeparateTitleAndArtistRowsForSamePlayerAndRound()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        (Guid hostUserId, string roomCode, string hostToken) = await fixture.CreateHostAndRoomAsync("Dual Host");
        Guid trackId = await fixture.InsertTrackAsync("Dual Song", "Dual Song", "Dual Artist", "/media/dual", isActive: true);
        PostgresStoreBundle pgStores = new(fixture.DataSource);
        StartedRoundRecord started = await pgStores.RoundStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, 1, 1, "_");

        PostgresRoomMembershipStore membership = new(fixture.DataSource);
        string sid = Guid.NewGuid().ToString("D");
        await membership.JoinRoomAsPlayerAsync(roomCode, sid, null, "Dual Player", CancellationToken.None);

        using RoomEventPersistenceHostedService service = new(
            pgStores.RoomEvents,
            pgStores.Projector,
            NullLogger<RoomEventPersistenceHostedService>.Instance,
            TimeSpan.FromMilliseconds(100),
            50);
        await service.StartAsync(CancellationToken.None);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 1,
                RoomCode: roomCode,
                OccurredAtUtc: now,
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(started.RoundId, 1, sid, Guid.NewGuid(), null, "Dual Player", RevealTarget.Artist, 4000, 460, 1)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 460, DisplayName: "Dual Player")));
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 2,
                RoomCode: roomCode,
                OccurredAtUtc: now.AddSeconds(3),
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(started.RoundId, 1, sid, Guid.NewGuid(), null, "Dual Player", RevealTarget.Title, 7000, 440, 1)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 900, DisplayName: "Dual Player")));
        // Duplicate title solve should be ignored cleanly without losing the artist row
        Assert.True(service.TryEnqueueEvent(
            new RoomEventEnvelope(
                Seq: 3,
                RoomCode: roomCode,
                OccurredAtUtc: now.AddSeconds(5),
                SchemaVersion: RoomEventEnvelope.CurrentSchemaVersion,
                Payload: new PartSolvedEvent(started.RoundId, 1, sid, Guid.NewGuid(), null, "Dual Player", RevealTarget.Title, 9000, 100, 1)),
            new RoomRelationalProjection(RoundNumber: 1, AuthoritativeTotalScore: 900, DisplayName: "Dual Player")));

        await service.DrainAsync();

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
