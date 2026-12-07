using System.Security.Claims;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Security;
using Npgsql;

namespace Musically.Tests;

public sealed class RoundPersistenceDatabaseFixture : IAsyncLifetime
{
	private const string SchemaName = "test_round_persistence";
	private string? _adminConnectionString;

	public NpgsqlDataSource? DataSource { get; private set; }

	public async Task InitializeAsync()
	{
		string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
		if (string.IsNullOrWhiteSpace(connectionString))
		{
			return;
		}

		_adminConnectionString = connectionString;
		await using (NpgsqlConnection adminConn = new(connectionString))
		{
			await adminConn.OpenAsync();

			bool hasPgcrypto = await adminConn.ExecuteScalarAsync<bool>(
				"SELECT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pgcrypto');");
			if (!hasPgcrypto)
			{
				try
				{
					await adminConn.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
				}
				catch (PostgresException)
				{
					// Ignore concurrent extension creation from sibling test fixtures.
				}
			}

			await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
			await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
		}

		NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
		{
			SearchPath = $"{SchemaName},public"
		};
		DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

		string repoRoot = ResolveRepoRoot();
		string v2Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V2__core_game_tables.sql"));
		string v3Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V3__room_music_source.sql"));
		string v4Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V4__sixty_second_rounds_and_dual_solve.sql"));
		string v5Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V5__unique_usernames.sql"));
		string v6Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V6__rounds_and_songs_hierarchy.sql"));
		string v7Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V7__stage_display_token.sql"));
		string v8Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V8__round_queued_tracks.sql"));
		string v9Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V9__room_moderation_and_blocklist.sql"));
		string v10Sql = await File.ReadAllTextAsync(
			Path.Combine(repoRoot, "Musically.Database", "migrations", "V10__room_options_and_reveal_speed.sql"));

		await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
		await using (NpgsqlCommand v2Cmd = new(v2Sql, schemaConn))
		{
			await v2Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v3Cmd = new(v3Sql, schemaConn))
		{
			await v3Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v4Cmd = new(v4Sql, schemaConn))
		{
			await v4Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v5Cmd = new(v5Sql, schemaConn))
		{
			await v5Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v6Cmd = new(v6Sql, schemaConn))
		{
			await v6Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v7Cmd = new(v7Sql, schemaConn))
		{
			await v7Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v8Cmd = new(v8Sql, schemaConn))
		{
			await v8Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v9Cmd = new(v9Sql, schemaConn))
		{
			await v9Cmd.ExecuteNonQueryAsync();
		}

		await using (NpgsqlCommand v10Cmd = new(v10Sql, schemaConn))
		{
			await v10Cmd.ExecuteNonQueryAsync();
		}
	}

	public async Task DisposeAsync()
	{
		if (DataSource is not null)
		{
			await DataSource.DisposeAsync();
		}

		if (!string.IsNullOrWhiteSpace(_adminConnectionString))
		{
			await using NpgsqlConnection adminConn = new(_adminConnectionString);
			await adminConn.OpenAsync();
			await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
		}
	}

	private static string ResolveRepoRoot()
	{
		DirectoryInfo? dir = new(AppContext.BaseDirectory);
		while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Musically.sln")))
		{
			dir = dir.Parent;
		}

		return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Musically.sln root.");
	}
}

public sealed class RoundPersistenceTests(RoundPersistenceDatabaseFixture fixture)
	: IClassFixture<RoundPersistenceDatabaseFixture>, IAsyncLifetime
{
	public async Task InitializeAsync()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
		await conn.ExecuteAsync(
			"TRUNCATE TABLE round_results, room_players, rounds, rooms, user_music_connections, tracks, data_protection_keys, users CASCADE;");
	}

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
	public async Task InMemoryRoomStateStore_SelectsUnusedTracksFallsBackAndVerifiesHost()
	{
		SelectedTrack trackA = new(Guid.NewGuid(), "Track A (Live)", "Track A", "Artist 1", null, "local", "/media/a", 0, 30000);
		SelectedTrack trackB = new(Guid.NewGuid(), "Track B", "Track B", "Artist 2", null, "local", "/media/b", 0, 30000);

		InMemoryRoomStateStore emptyStore = new([]);
		await Assert.ThrowsAsync<InvalidOperationException>(() => emptyStore.SelectNextTrackAsync("ABCD"));

		InMemoryRoomStateStore store = new([trackA, trackB]);
		Guid hostUserId = Guid.NewGuid();
		string hostToken = SecurityGuards.GenerateHostToken();
		store.RegisterRoom("ABCD", hostUserId, SecurityGuards.HashHostToken(hostToken), 5, "local-1");

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			store.StartRoundAsync("ABCD", hostUserId, "wrong-token", 1, "_____"));
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			store.StartRoundAsync("ABCD", Guid.NewGuid(), hostToken, 1, "_____"));

		StartedRoundRecord round1 = await store.StartRoundAsync("ABCD", hostUserId, hostToken, 1, "_______");
		StartedRoundRecord round2 = await store.StartRoundAsync("ABCD", hostUserId, hostToken, 2, "_______");
		Assert.NotEqual(round1.Track.TrackId, round2.Track.TrackId);

		// Exhausted -> falls back cleanly to one of the active tracks.
		StartedRoundRecord round3 = await store.StartRoundAsync("ABCD", hostUserId, hostToken, 3, "_______");
		Assert.Contains(round3.Track.TrackId, new[] { trackA.TrackId, trackB.TrackId });

		await store.MarkPlaybackStartedAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow);
		await store.MarkRoundPausedAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow, 4500);
		await store.MarkRoundResumedAsync("ABCD", round1.RoundId, 1200, 4500);
		await store.UpdatePlaybackOffsetAsync("ABCD", round1.RoundId, 500, 8000);
		await store.UpdatePlayerConnectionAsync("ABCD", Guid.NewGuid().ToString("D"), true);
		await store.CompleteRoundAsync("ABCD", round1.RoundId, DateTimeOffset.UtcNow);
		await store.FinishRoomAsync("ABCD");
		await store.UpdateHeartbeatAsync("ABCD", "local-1");
		await store.UpdateHeartbeatsAsync(["ABCD"], "local-1");
	}

	[Fact]
	public async Task RoundPersistence_BatchesAt50ItemsImmediatelyAndIsIdempotent()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("Host50");
		Guid trackId = await InsertTrackAsync("Midnight Skyline (Radio Edit)", "Midnight Skyline", "Sample Quartet", "/media/m1", true);

		PostgresRoomStateStore stateStore = new(fixture.DataSource);
		StartedRoundRecord round1 = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "________ _______");
		Assert.Equal(trackId, round1.Track.TrackId);

		// Long interval proves flushing happened via the 50-item threshold, not the timer.
		using RoundPersistenceHostedService service = new(
			fixture.DataSource,
			NullLogger<RoundPersistenceHostedService>.Instance,
			TimeSpan.FromSeconds(30),
			batchSize: 50);

		await service.StartAsync(CancellationToken.None);

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		List<string> sessionIds = [];
		for (int i = 0; i < 49; i++)
		{
			string sid = Guid.NewGuid().ToString("D").ToLowerInvariant();
			sessionIds.Add(sid);
			await directory.JoinRoomAsPlayerAsync(roomCode, sid, null, $"Player {i}");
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

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("HostTimer");
		_ = await InsertTrackAsync("Paper Lanterns", "Paper Lanterns", "glass & cedar", "/media/p1", true);

		PostgresRoomStateStore stateStore = new(fixture.DataSource);
		StartedRoundRecord round = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "_____ ________");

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

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("HostClaim");
		_ = await InsertTrackAsync("Electric Harbor - Live", "Electric Harbor", "harborline", "/media/e1", true);

		UserSyncService userSync = new(fixture.DataSource, Microsoft.Extensions.Options.Options.Create(new AuthOptions()));
		UserRecord claimedUser = await userSync.UpsertUserFromPrincipalAsync(
			new ClaimsPrincipal(new ClaimsIdentity(
			[
				new Claim("sub", "guest-claimer-sub"),
				new Claim("email", "claimer@musically.test"),
				new Claim("email_verified", "true"),
				new Claim("name", "Claimed Player")
			],
			"oidc")));

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		string guestSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
		await directory.JoinRoomAsPlayerAsync(roomCode, guestSid, null, "Guest Before Claim");

		// Simulate POST /api/profile/claim-guest setting room_players.user_id while solve event had UserId = null.
		await using (NpgsqlConnection claimConn = await fixture.DataSource.OpenConnectionAsync())
		{
			await claimConn.ExecuteAsync(
				"UPDATE room_players SET user_id = @UserId WHERE room_code = @RoomCode AND player_session_id = @Sid;",
				new { claimedUser.UserId, RoomCode = roomCode, Sid = guestSid });
		}

		PostgresRoomStateStore stateStore = new(fixture.DataSource);
		StartedRoundRecord round = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "________ ______");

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
		await directory.JoinRoomAsPlayerAsync(roomCode, signedInSid, null, "Late Claim");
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
	public async Task PostgresRoomStateStore_SelectNextTrack_PrefersUnusedActiveTracksAndScopesByProvider()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("HostTracks");
		PostgresRoomStateStore stateStore = new(fixture.DataSource);

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			stateStore.SelectNextTrackAsync(roomCode));

		Guid inactiveId = await InsertTrackAsync("Inactive Song", "Inactive Song", "Nobody", "/media/off", false);
		Guid spotifyTrackId = await InsertTrackAsync("Spotify Only", "Spotify Only", "Band S", null, true, "spotify", "spotify:track:222");

		// Local room must ignore inactive tracks and tracks from other providers ('spotify')
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			stateStore.SelectNextTrackAsync(roomCode));

		Guid activeLocal1 = await InsertTrackAsync("Active One (Remaster)", "Active One", "Band 1", "/media/a1", true);
		Guid activeLocal2 = await InsertTrackAsync("Active Two", "Active Two", "Band 2", "/media/a2", true);

		SelectedTrack preview = await stateStore.SelectNextTrackAsync(roomCode);
		Assert.NotEqual(inactiveId, preview.TrackId);
		Assert.NotEqual(spotifyTrackId, preview.TrackId);
		Assert.Contains(preview.TrackId, new[] { activeLocal1, activeLocal2 });

		StartedRoundRecord r1 = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "___");
		StartedRoundRecord r2 = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 2, "___");

		Assert.NotEqual(r1.Track.TrackId, r2.Track.TrackId);
		Assert.Contains(r1.Track.TrackId, new[] { activeLocal1, activeLocal2 });
		Assert.Contains(r2.Track.TrackId, new[] { activeLocal1, activeLocal2 });
		Assert.Equal("local", r1.Track.ProviderType);
		Assert.Equal("local", r2.Track.ProviderType);

		SelectedTrack fallback = await stateStore.SelectNextTrackAsync(roomCode);
		Assert.Contains(fallback.TrackId, new[] { activeLocal1, activeLocal2 });

		// Spotify room draws only 'spotify' tracks and never 'local' tracks
		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		CreateRoomResultDto spotifyRoom = await directory.CreateRoomAsync(
			hostUserId,
			"Spotify Host",
			10,
			"replica-spotify-1",
			"spotify",
			"pl-1");

		SelectedTrack spotifyPreview = await stateStore.SelectNextTrackAsync(spotifyRoom.RoomCode);
		Assert.Equal(spotifyTrackId, spotifyPreview.TrackId);
		Assert.Equal("spotify", spotifyPreview.ProviderType);
		Assert.Equal("spotify:track:222", spotifyPreview.PlaybackUri);

		StartedRoundRecord spotifyRound = await stateStore.StartRoundAsync(spotifyRoom.RoomCode, hostUserId, spotifyRoom.HostToken, 1, "___");
		Assert.Equal(spotifyTrackId, spotifyRound.Track.TrackId);
		Assert.Equal("spotify", spotifyRound.Track.ProviderType);
		Assert.Equal("spotify:track:222", spotifyRound.Track.PlaybackUri);
	}

	[Fact]
	public async Task PostgresRoomStateStore_RoundLifecycleTransitionsAndPlayerConnection()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("HostLifecycle");
		_ = await InsertTrackAsync("Starlight Boulevard", "Starlight Boulevard", "Echo Valley", "/media/s1", true);

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		string playerSid = Guid.NewGuid().ToString("D");
		await directory.JoinRoomAsPlayerAsync(roomCode, playerSid, null, "Conn Player");

		PostgresRoomStateStore store = new(fixture.DataSource);

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			store.StartRoundAsync(roomCode, hostUserId, "bad-token", 1, "___"));
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			store.StartRoundAsync(roomCode, Guid.NewGuid(), hostToken, 1, "___"));

		StartedRoundRecord round = await store.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "_________ _________");
		Assert.Equal(1, round.RoundNumber);

		DateTimeOffset startedAt = DateTimeOffset.UtcNow;
		await store.MarkPlaybackStartedAsync(roomCode, round.RoundId, startedAt);
		await store.UpdatePlaybackOffsetAsync(roomCode, round.RoundId, 450, 7200);
		await store.MarkRoundPausedAsync(roomCode, round.RoundId, startedAt.AddSeconds(8), 7950);
		await store.MarkRoundResumedAsync(roomCode, round.RoundId, 2500, 7950);
		await store.UpdatePlayerConnectionAsync(roomCode, playerSid.ToUpperInvariant(), false);
		await store.CompleteRoundAsync(roomCode, round.RoundId, startedAt.AddSeconds(32));
		await store.FinishRoomAsync(roomCode);

		await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
		string? roomStatus = await conn.ExecuteScalarAsync<string>(
			"SELECT status FROM rooms WHERE room_code = @RoomCode;",
			new { RoomCode = roomCode });
		bool playerConnected = await conn.ExecuteScalarAsync<bool>(
			"SELECT is_connected FROM room_players WHERE room_code = @RoomCode AND player_session_id = @Sid;",
			new { RoomCode = roomCode, Sid = playerSid.ToLowerInvariant() });
		(int PausedMs, int DriftMs, int OffsetMs, DateTime? EndedAt) roundRow =
			await conn.QuerySingleAsync<(int, int, int, DateTime?)>(
				"""
				SELECT paused_duration_ms, drift_adjustment_ms, last_known_audio_offset_ms, ended_at_utc
				FROM rounds
				WHERE round_id = @RoundId;
				""",
				new { round.RoundId });

		Assert.Equal(nameof(RoomStatus.Finished), roomStatus);
		Assert.False(playerConnected);
		Assert.Equal(2500, roundRow.PausedMs);
		Assert.Equal(450, roundRow.DriftMs);
		Assert.Equal(7950, roundRow.OffsetMs);
		Assert.NotNull(roundRow.EndedAt);
	}

	[Fact]
	public async Task PostgresRoomStateStore_ClaimAbandonedActiveRooms_ClaimsOnlyStaleActiveRoomsAndLoadsFullState()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		Guid trackId = await InsertTrackAsync("Golden Hour Drive", "Golden Hour Drive", "The Neon Pines", "/media/g1", true);

		(Guid hostId, string staleOtherRoom, string staleOtherToken) = await CreateHostAndRoomAsync("HostA", "dead-replica");
		(_, string staleSameRoom, string staleSameToken) = await CreateHostAndRoomAsync("HostB", "new-replica", existingHostId: hostId);
		(_, string liveRoom, string liveToken) = await CreateHostAndRoomAsync("HostC", "live-replica", existingHostId: hostId);
		(_, string lobbyRoom, _) = await CreateHostAndRoomAsync("HostD", "dead-replica", existingHostId: hostId);

		PostgresRoomStateStore store = new(fixture.DataSource);
		StartedRoundRecord roundA = await store.StartRoundAsync(staleOtherRoom, hostId, staleOtherToken, 1, "______ ____ _____");
		StartedRoundRecord roundB = await store.StartRoundAsync(staleSameRoom, hostId, staleSameToken, 1, "______ ____ _____");
		StartedRoundRecord roundC = await store.StartRoundAsync(liveRoom, hostId, liveToken, 1, "______ ____ _____");

		DateTimeOffset now = DateTimeOffset.UtcNow;
		await store.MarkPlaybackStartedAsync(staleOtherRoom, roundA.RoundId, now.AddSeconds(-15));
		await store.UpdatePlaybackOffsetAsync(staleOtherRoom, roundA.RoundId, 500, 12000);
		await store.MarkPlaybackStartedAsync(staleSameRoom, roundB.RoundId, now.AddSeconds(-15));
		await store.MarkRoundPausedAsync(staleSameRoom, roundB.RoundId, now.AddSeconds(-10), 5000);
		await store.MarkPlaybackStartedAsync(liveRoom, roundC.RoundId, now.AddSeconds(-2));

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		string solverSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
		string nonSolverSid = Guid.NewGuid().ToString("D").ToLowerInvariant();
		await directory.JoinRoomAsPlayerAsync(staleOtherRoom, solverSid, hostId, "Fast Solver");
		await directory.JoinRoomAsPlayerAsync(staleOtherRoom, nonSolverSid, null, "Still Guessing");

		using RoundPersistenceHostedService persistence = new(fixture.DataSource);
		await persistence.EnqueueAsync(new RoundSolveEvent(
			roundA.RoundId,
			staleOtherRoom,
			1,
			solverSid,
			hostId,
			"Fast Solver",
			3100,
			912,
			912,
			now.AddSeconds(-11)));
		await persistence.DrainPendingAsync();

		// Age heartbeats for staleOtherRoom, staleSameRoom, and lobbyRoom (> 5s stale). Keep liveRoom fresh.
		await using (NpgsqlConnection ageConn = await fixture.DataSource.OpenConnectionAsync())
		{
			await ageConn.ExecuteAsync(
				"UPDATE rooms SET heartbeat_utc = now() - interval '15 seconds' WHERE room_code = ANY(@Codes);",
				new { Codes = new[] { staleOtherRoom, staleSameRoom, lobbyRoom } });
			await ageConn.ExecuteAsync(
				"UPDATE rooms SET heartbeat_utc = now() WHERE room_code = @LiveCode;",
				new { LiveCode = liveRoom });
		}

		// Two concurrent claim attempts must not double-claim the same abandoned rooms.
		IReadOnlyList<RecoveredRoomRecord>[] results = await Task.WhenAll(
			store.ClaimAbandonedActiveRoomsAsync("new-replica", TimeSpan.FromSeconds(5)),
			store.ClaimAbandonedActiveRoomsAsync("competitor-replica", TimeSpan.FromSeconds(5)));

		List<RecoveredRoomRecord> allClaimed = results.SelectMany(r => r).ToList();
		Assert.Equal(2, allClaimed.Count);

		RecoveredRoomRecord? recoveredA = Assert.Single(allClaimed, r => r.RoomCode == staleOtherRoom);
		RecoveredRoomRecord? recoveredB = Assert.Single(allClaimed, r => r.RoomCode == staleSameRoom);
		Assert.DoesNotContain(allClaimed, r => r.RoomCode == liveRoom);
		Assert.DoesNotContain(allClaimed, r => r.RoomCode == lobbyRoom);

		Assert.Equal(RoomStatus.Playing, recoveredA.Status);
		Assert.NotNull(recoveredA.CurrentRound);
		Assert.Equal(roundA.RoundId, recoveredA.CurrentRound.RoundId);
		Assert.Equal(trackId, recoveredA.CurrentRound.Track.TrackId);
		Assert.Equal(500, recoveredA.CurrentRound.DriftAdjustmentMs);
		Assert.Equal(12000, recoveredA.CurrentRound.LastKnownAudioOffsetMs);
		Assert.Equal(2, recoveredA.Players.Count);
		RecoveredRoundSolve solve = Assert.Single(recoveredA.CurrentRoundSolves);
		Assert.Equal(solverSid, solve.PlayerSessionId);
		Assert.Equal(912, solve.PointsAwarded);

		Assert.Equal(RoomStatus.Paused, recoveredB.Status);
		Assert.NotNull(recoveredB.CurrentRound);
		Assert.NotNull(recoveredB.CurrentRound.PausedAtUtc);
	}

	private async Task<(Guid HostUserId, string RoomCode, string HostToken)> CreateHostAndRoomAsync(
		string hostName,
		string ownerInstanceId = "test-replica-1",
		Guid? existingHostId = null)
	{
		if (fixture.DataSource is null)
		{
			throw new InvalidOperationException("Database fixture is not initialized.");
		}

		Guid hostUserId;
		if (existingHostId.HasValue)
		{
			hostUserId = existingHostId.Value;
		}
		else
		{
			UserSyncService userSync = new(
				fixture.DataSource,
				Microsoft.Extensions.Options.Options.Create(new AuthOptions()));

			UserRecord user = await userSync.UpsertUserFromPrincipalAsync(
				new ClaimsPrincipal(new ClaimsIdentity(
				[
					new Claim("sub", $"sub-{Guid.NewGuid():N}"),
					new Claim("email", $"{Guid.NewGuid():N}@musically.test"),
					new Claim("email_verified", "true"),
					new Claim("name", hostName)
				],
				"oidc")));
			hostUserId = user.UserId;
		}

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		CreateRoomResultDto created = await directory.CreateRoomAsync(
			hostUserId,
			hostName,
			10,
			ownerInstanceId);

		return (hostUserId, created.RoomCode, created.HostToken);
	}

	[Fact]
	public async Task RoundPersistence_AllowsSeparateTitleAndArtistRowsForSamePlayerAndRound()
	{
		if (fixture.DataSource is null)
		{
			return;
		}

		(Guid hostUserId, string roomCode, string hostToken) = await CreateHostAndRoomAsync("Dual Host");
		Guid trackId = await InsertTrackAsync("Dual Song", "Dual Song", "Dual Artist", "/media/dual", isActive: true);
		PostgresRoomStateStore stateStore = new(fixture.DataSource);
		StartedRoundRecord started = await stateStore.StartRoundAsync(roomCode, hostUserId, hostToken, 1, "_");

		PostgresRoomDirectoryService directory = new(fixture.DataSource);
		string sid = Guid.NewGuid().ToString("D");
		await directory.JoinRoomAsPlayerAsync(roomCode, sid, null, "Dual Player", CancellationToken.None);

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

	private async Task<Guid> InsertTrackAsync(
		string rawTitle,
		string cleanTitle,
		string artistName,
		string? audioUrl,
		bool isActive,
		string providerType = "local",
		string? externalTrackId = null)
	{
		if (fixture.DataSource is null)
		{
			throw new InvalidOperationException("Database fixture is not initialized.");
		}

		Guid trackId = Guid.NewGuid();
		const string sql = """
			INSERT INTO tracks (
			    track_id,
			    provider_type,
			    external_track_id,
			    raw_title,
			    clean_title,
			    artist_name,
			    audio_url,
			    start_offset_ms,
			    duration_ms,
			    is_active
			) VALUES (
			    @TrackId,
			    @ProviderType,
			    @ExternalTrackId,
			    @RawTitle,
			    @CleanTitle,
			    @ArtistName,
			    @AudioUrl,
			    0,
			    30000,
			    @IsActive
			);
			""";

		await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
		await conn.ExecuteAsync(sql, new
		{
			TrackId = trackId,
			ProviderType = providerType,
			ExternalTrackId = externalTrackId,
			RawTitle = rawTitle,
			CleanTitle = cleanTitle,
			ArtistName = artistName,
			AudioUrl = audioUrl,
			IsActive = isActive
		});

		return trackId;
	}
}
