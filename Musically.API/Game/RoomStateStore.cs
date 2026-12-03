using System.Collections.Concurrent;
using System.Security.Cryptography;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Security;
using Npgsql;

namespace Musically.API.Game;

public sealed record SelectedTrack(
	Guid TrackId,
	string RawTitle,
	string CleanTitle,
	string ArtistName,
	string? AlbumArtUrl,
	string ProviderType,
	string PlaybackUri,
	int StartOffsetMs,
	int DurationMs);

public sealed record StartedRoundRecord(
	Guid RoundId,
	string RoomCode,
	int RoundNumber,
	int TotalRounds,
	int RevealSeed,
	string MaskedInitial,
	SelectedTrack Track);

public sealed record RecoveredRoundRecord(
	Guid RoundId,
	int RoundNumber,
	int RevealSeed,
	DateTimeOffset? StartedAtUtc,
	DateTimeOffset? PausedAtUtc,
	int PausedDurationMs,
	int DriftAdjustmentMs,
	int LastKnownAudioOffsetMs,
	DateTimeOffset? EndedAtUtc,
	SelectedTrack Track);

public sealed record RecoveredRoomPlayer(
	string PlayerSessionId,
	Guid PublicPlayerId,
	Guid? UserId,
	string DisplayName,
	int TotalScore,
	bool IsConnected,
	DateTimeOffset LastSeenUtc);

public sealed record RecoveredRoundSolve(
	Guid RoundId,
	string PlayerSessionId,
	Guid? UserId,
	int PointsAwarded,
	int SolveTimeMs,
	DateTimeOffset CreatedAtUtc);

public sealed record RecoveredRoomRecord(
	string RoomCode,
	Guid HostUserId,
	string HostName,
	string HostTokenHash,
	RoomStatus Status,
	int CurrentRoundNumber,
	int TotalRounds,
	string OwnerInstanceId,
	DateTimeOffset HeartbeatUtc,
	RecoveredRoundRecord? CurrentRound,
	IReadOnlyList<RecoveredRoomPlayer> Players,
	IReadOnlyList<RecoveredRoundSolve> CurrentRoundSolves);

/// <summary>
/// Persistence store for round lifecycle transitions, track selection, player connection state,
/// heartbeats, and crash/restart room lease recovery (never invoked on tick or guess hot paths).
/// </summary>
public interface IRoomStateStore
{
	Task<SelectedTrack> SelectNextTrackAsync(
		string roomCode,
		CancellationToken cancellationToken = default);

	Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default);

	Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default);

	Task MarkPlaybackStartedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset startedAtUtc,
		CancellationToken cancellationToken = default);

	Task MarkRoundPausedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset pausedAtUtc,
		int lastKnownAudioOffsetMs = 0,
		CancellationToken cancellationToken = default);

	Task MarkRoundResumedAsync(
		string roomCode,
		Guid roundId,
		int pausedDurationMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default);

	Task UpdatePlaybackOffsetAsync(
		string roomCode,
		Guid roundId,
		int driftAdjustmentMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default);

	Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CancellationToken cancellationToken = default);

	Task FinishRoomAsync(
		string roomCode,
		CancellationToken cancellationToken = default);

	Task UpdateHeartbeatAsync(
		string roomCode,
		string ownerInstanceId,
		CancellationToken cancellationToken = default);

	Task UpdateHeartbeatsAsync(
		IReadOnlyCollection<string> roomCodes,
		string ownerInstanceId,
		CancellationToken cancellationToken = default);

	Task UpdatePlayerConnectionAsync(
		string roomCode,
		string playerSessionId,
		bool isConnected,
		CancellationToken cancellationToken = default);

	Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		CancellationToken cancellationToken = default);
}

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomStateStore"/> using Dapper and <see cref="NpgsqlDataSource"/>.
/// </summary>
public sealed class PostgresRoomStateStore(NpgsqlDataSource dataSource) : IRoomStateStore
{
	private sealed record RoomLockRow(
		string RoomCode,
		Guid HostUserId,
		string HostTokenHash,
		string Status,
		int CurrentRoundNumber,
		int TotalRounds);

	private sealed record ClaimedRoomRow(
		string RoomCode,
		Guid HostUserId,
		string HostName,
		string HostTokenHash,
		string Status,
		int CurrentRoundNumber,
		int TotalRounds,
		string OwnerInstanceId,
		DateTime HeartbeatUtc);

	private sealed record RecoveredRoundDbRow(
		Guid RoundId,
		string RoomCode,
		int RoundNumber,
		int RevealSeed,
		DateTime? StartedAtUtc,
		DateTime? PausedAtUtc,
		int PausedDurationMs,
		int DriftAdjustmentMs,
		int LastKnownAudioOffsetMs,
		DateTime? EndedAtUtc,
		Guid TrackId,
		string RawTitle,
		string CleanTitle,
		string ArtistName,
		string? AlbumArtUrl,
		string ProviderType,
		string PlaybackUri,
		int StartOffsetMs,
		int DurationMs);

	private sealed record RecoveredPlayerDbRow(
		string RoomCode,
		string PlayerSessionId,
		Guid PublicPlayerId,
		Guid? UserId,
		string DisplayName,
		int TotalScore,
		bool IsConnected,
		DateTime LastSeenUtc);

	private sealed record RecoveredSolveDbRow(
		Guid RoundId,
		string PlayerSessionId,
		Guid? UserId,
		int PointsAwarded,
		int SolveTimeMs,
		DateTime CreatedAtUtc);

	private const string SelectNextTrackSql = """
		SELECT
		    t.track_id AS TrackId,
		    t.raw_title AS RawTitle,
		    t.clean_title AS CleanTitle,
		    t.artist_name AS ArtistName,
		    t.album_art_url AS AlbumArtUrl,
		    t.provider_type AS ProviderType,
		    COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
		    t.start_offset_ms AS StartOffsetMs,
		    t.duration_ms AS DurationMs
		FROM tracks t
		WHERE t.is_active = true
		ORDER BY EXISTS (
		    SELECT 1
		    FROM rounds r
		    WHERE r.room_code = @RoomCode
		      AND r.track_id = t.track_id
		) ASC, random()
		LIMIT 1;
		""";

	public async Task<SelectedTrack> SelectNextTrackAsync(
		string roomCode,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

		SelectedTrack? track = await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
			new CommandDefinition(SelectNextTrackSql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));

		return track ?? throw new InvalidOperationException("No active tracks are available.");
	}

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, cancellationToken);

	private async Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

		const string lockRoomSql = """
			SELECT
			    room_code AS RoomCode,
			    host_user_id AS HostUserId,
			    host_token_hash AS HostTokenHash,
			    status AS Status,
			    current_round_number AS CurrentRoundNumber,
			    total_rounds AS TotalRounds
			FROM rooms
			WHERE room_code = @RoomCode
			FOR UPDATE;
			""";

		RoomLockRow? room = await connection.QuerySingleOrDefaultAsync<RoomLockRow>(
			new CommandDefinition(lockRoomSql, new { RoomCode = normalizedCode }, transaction: transaction, cancellationToken: cancellationToken));

		if (room is null)
		{
			throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
		}

		if (room.HostUserId != hostUserId ||
		    (verifyHostToken && !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash)))
		{
			throw new InvalidOperationException("Invalid host credentials for this room.");
		}

		RoomStatus currentStatus = ParseRoomStatus(room.Status);
		if (currentStatus == RoomStatus.Finished)
		{
			throw new InvalidOperationException($"Room '{normalizedCode}' has already finished.");
		}

		if (roundNumber < 1 || roundNumber > room.TotalRounds)
		{
			throw new InvalidOperationException($"Round number {roundNumber} is outside room total rounds (1..{room.TotalRounds}).");
		}

		SelectedTrack? track = await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
			new CommandDefinition(SelectNextTrackSql, new { RoomCode = normalizedCode }, transaction: transaction, cancellationToken: cancellationToken));

		if (track is null)
		{
			throw new InvalidOperationException("No active tracks are available.");
		}

		Guid roundId = Guid.NewGuid();
		int revealSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);

		const string insertRoundSql = """
			INSERT INTO rounds (
			    round_id,
			    room_code,
			    round_number,
			    track_id,
			    reveal_seed
			) VALUES (
			    @RoundId,
			    @RoomCode,
			    @RoundNumber,
			    @TrackId,
			    @RevealSeed
			);
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				insertRoundSql,
				new
				{
					RoundId = roundId,
					RoomCode = normalizedCode,
					RoundNumber = roundNumber,
					track.TrackId,
					RevealSeed = revealSeed
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		const string updateRoomSql = """
			UPDATE rooms
			SET current_round_number = @RoundNumber,
			    status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				updateRoomSql,
				new
				{
					RoomCode = normalizedCode,
					RoundNumber = roundNumber,
					Status = nameof(RoomStatus.Buffering)
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		await transaction.CommitAsync(cancellationToken);

		return new StartedRoundRecord(
			roundId,
			normalizedCode,
			roundNumber,
			room.TotalRounds,
			revealSeed,
			maskedInitial ?? string.Empty,
			track);
	}

	public async Task MarkPlaybackStartedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset startedAtUtc,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rounds
			SET started_at_utc = @StartedAtUtc,
			    paused_at_utc = NULL
			WHERE round_id = @RoundId
			  AND room_code = @RoomCode;

			UPDATE rooms
			SET status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				RoundId = roundId,
				StartedAtUtc = startedAtUtc.UtcDateTime,
				Status = nameof(RoomStatus.Playing)
			},
			cancellationToken);
	}

	public async Task MarkRoundPausedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset pausedAtUtc,
		int lastKnownAudioOffsetMs = 0,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rounds
			SET paused_at_utc = @PausedAtUtc,
			    last_known_audio_offset_ms = @LastKnownAudioOffsetMs
			WHERE round_id = @RoundId
			  AND room_code = @RoomCode;

			UPDATE rooms
			SET status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				RoundId = roundId,
				PausedAtUtc = pausedAtUtc.UtcDateTime,
				LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs),
				Status = nameof(RoomStatus.Paused)
			},
			cancellationToken);
	}

	public async Task MarkRoundResumedAsync(
		string roomCode,
		Guid roundId,
		int pausedDurationMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rounds
			SET paused_at_utc = NULL,
			    paused_duration_ms = @PausedDurationMs,
			    last_known_audio_offset_ms = @LastKnownAudioOffsetMs
			WHERE round_id = @RoundId
			  AND room_code = @RoomCode;

			UPDATE rooms
			SET status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				RoundId = roundId,
				PausedDurationMs = Math.Max(0, pausedDurationMs),
				LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs),
				Status = nameof(RoomStatus.Playing)
			},
			cancellationToken);
	}

	public async Task UpdatePlaybackOffsetAsync(
		string roomCode,
		Guid roundId,
		int driftAdjustmentMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rounds
			SET drift_adjustment_ms = @DriftAdjustmentMs,
			    last_known_audio_offset_ms = @LastKnownAudioOffsetMs
			WHERE round_id = @RoundId
			  AND room_code = @RoomCode;

			UPDATE rooms
			SET heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				RoundId = roundId,
				DriftAdjustmentMs = driftAdjustmentMs,
				LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs)
			},
			cancellationToken);
	}

	public async Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rounds
			SET ended_at_utc = @EndedAtUtc,
			    paused_at_utc = NULL
			WHERE round_id = @RoundId
			  AND room_code = @RoomCode;

			UPDATE rooms
			SET status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				RoundId = roundId,
				EndedAtUtc = endedAtUtc.UtcDateTime,
				Status = nameof(RoomStatus.RoundSummary)
			},
			cancellationToken);
	}

	public async Task FinishRoomAsync(
		string roomCode,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			UPDATE rooms
			SET status = @Status,
			    heartbeat_utc = now()
			WHERE room_code = @RoomCode;
			""";

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await connection.ExecuteAsync(
			new CommandDefinition(
				sql,
				new
				{
					RoomCode = normalizedCode,
					Status = nameof(RoomStatus.Finished)
				},
				cancellationToken: cancellationToken));
	}

	public async Task UpdateHeartbeatAsync(
		string roomCode,
		string ownerInstanceId,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);

		const string sql = """
			UPDATE rooms
			SET heartbeat_utc = now(),
			    owner_instance_id = @OwnerInstanceId
			WHERE room_code = @RoomCode;
			""";

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await connection.ExecuteAsync(
			new CommandDefinition(
				sql,
				new
				{
					RoomCode = normalizedCode,
					OwnerInstanceId = ownerInstanceId.Trim()
				},
				cancellationToken: cancellationToken));
	}

	public async Task UpdateHeartbeatsAsync(
		IReadOnlyCollection<string> roomCodes,
		string ownerInstanceId,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(roomCodes);
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);

		string[] normalizedCodes = roomCodes
			.Select(PostgresRoomDirectoryService.ValidateRoomCodeOrThrow)
			.Distinct(StringComparer.Ordinal)
			.ToArray();

		if (normalizedCodes.Length == 0)
		{
			return;
		}

		const string sql = """
			UPDATE rooms
			SET heartbeat_utc = now(),
			    owner_instance_id = @OwnerInstanceId
			WHERE room_code = ANY(@RoomCodes);
			""";

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await connection.ExecuteAsync(
			new CommandDefinition(
				sql,
				new
				{
					RoomCodes = normalizedCodes,
					OwnerInstanceId = ownerInstanceId.Trim()
				},
				cancellationToken: cancellationToken));
	}

	public async Task UpdatePlayerConnectionAsync(
		string roomCode,
		string playerSessionId,
		bool isConnected,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		string normalizedSessionId = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);

		const string sql = """
			UPDATE room_players
			SET is_connected = @IsConnected,
			    last_seen_utc = now()
			WHERE room_code = @RoomCode
			  AND player_session_id = @PlayerSessionId;
			""";

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await connection.ExecuteAsync(
			new CommandDefinition(
				sql,
				new
				{
					RoomCode = normalizedCode,
					PlayerSessionId = normalizedSessionId,
					IsConnected = isConnected
				},
				cancellationToken: cancellationToken));
	}

	public async Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
		long staleAfterMs = (long)Math.Max(0, staleAfter.TotalMilliseconds);
		string trimmedOwner = ownerInstanceId.Trim();

		const string claimSql = """
			WITH claimed AS (
			    UPDATE rooms
			    SET owner_instance_id = @OwnerInstanceId,
			        heartbeat_utc = now()
			    WHERE status IN ('Buffering', 'Playing', 'Paused', '1', '2', '3')
			      AND heartbeat_utc < now() - (@StaleAfterMs * interval '1 millisecond')
			    RETURNING
			        room_code AS RoomCode,
			        host_user_id AS HostUserId,
			        host_name AS HostName,
			        host_token_hash AS HostTokenHash,
			        status AS Status,
			        current_round_number AS CurrentRoundNumber,
			        total_rounds AS TotalRounds,
			        owner_instance_id AS OwnerInstanceId,
			        heartbeat_utc AS HeartbeatUtc
			)
			SELECT
			    RoomCode,
			    HostUserId,
			    HostName,
			    HostTokenHash,
			    Status,
			    CurrentRoundNumber,
			    TotalRounds,
			    OwnerInstanceId,
			    HeartbeatUtc
			FROM claimed
			ORDER BY RoomCode ASC;
			""";

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

		List<ClaimedRoomRow> claimedRooms = (await connection.QueryAsync<ClaimedRoomRow>(
			new CommandDefinition(
				claimSql,
				new
				{
					OwnerInstanceId = trimmedOwner,
					StaleAfterMs = staleAfterMs
				},
				transaction: transaction,
				cancellationToken: cancellationToken))).ToList();

		if (claimedRooms.Count == 0)
		{
			await transaction.CommitAsync(cancellationToken);
			return [];
		}

		string[] roomCodes = claimedRooms.Select(r => r.RoomCode).ToArray();

		const string roundsSql = """
			SELECT
			    r.round_id AS RoundId,
			    r.room_code AS RoomCode,
			    r.round_number AS RoundNumber,
			    r.reveal_seed AS RevealSeed,
			    r.started_at_utc AS StartedAtUtc,
			    r.paused_at_utc AS PausedAtUtc,
			    r.paused_duration_ms AS PausedDurationMs,
			    r.drift_adjustment_ms AS DriftAdjustmentMs,
			    r.last_known_audio_offset_ms AS LastKnownAudioOffsetMs,
			    r.ended_at_utc AS EndedAtUtc,
			    t.track_id AS TrackId,
			    t.raw_title AS RawTitle,
			    t.clean_title AS CleanTitle,
			    t.artist_name AS ArtistName,
			    t.album_art_url AS AlbumArtUrl,
			    t.provider_type AS ProviderType,
			    COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
			    t.start_offset_ms AS StartOffsetMs,
			    t.duration_ms AS DurationMs
			FROM rounds r
			INNER JOIN tracks t ON t.track_id = r.track_id
			INNER JOIN rooms rm ON rm.room_code = r.room_code
			WHERE r.room_code = ANY(@RoomCodes)
			  AND r.round_number = rm.current_round_number;
			""";

		List<RecoveredRoundDbRow> roundRows = (await connection.QueryAsync<RecoveredRoundDbRow>(
			new CommandDefinition(roundsSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
			.ToList();

		const string playersSql = """
			SELECT
			    room_code AS RoomCode,
			    player_session_id AS PlayerSessionId,
			    public_player_id AS PublicPlayerId,
			    user_id AS UserId,
			    display_name AS DisplayName,
			    total_score AS TotalScore,
			    is_connected AS IsConnected,
			    last_seen_utc AS LastSeenUtc
			FROM room_players
			WHERE room_code = ANY(@RoomCodes)
			ORDER BY total_score DESC, last_seen_utc ASC;
			""";

		List<RecoveredPlayerDbRow> playerRows = (await connection.QueryAsync<RecoveredPlayerDbRow>(
			new CommandDefinition(playersSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
			.ToList();

		Guid[] roundIds = roundRows.Select(r => r.RoundId).Distinct().ToArray();
		List<RecoveredSolveDbRow> solveRows = [];
		if (roundIds.Length > 0)
		{
			const string solvesSql = """
				SELECT
				    round_id AS RoundId,
				    player_session_id AS PlayerSessionId,
				    user_id AS UserId,
				    points_awarded AS PointsAwarded,
				    solve_time_ms AS SolveTimeMs,
				    created_at_utc AS CreatedAtUtc
				FROM round_results
				WHERE round_id = ANY(@RoundIds)
				ORDER BY created_at_utc ASC;
				""";

			solveRows = (await connection.QueryAsync<RecoveredSolveDbRow>(
				new CommandDefinition(solvesSql, new { RoundIds = roundIds }, transaction: transaction, cancellationToken: cancellationToken)))
				.ToList();
		}

		await transaction.CommitAsync(cancellationToken);

		Dictionary<string, RecoveredRoundDbRow> roundsByRoom = roundRows.ToDictionary(r => r.RoomCode, StringComparer.Ordinal);
		ILookup<string, RecoveredPlayerDbRow> playersByRoom = playerRows.ToLookup(p => p.RoomCode, StringComparer.Ordinal);
		ILookup<Guid, RecoveredSolveDbRow> solvesByRound = solveRows.ToLookup(s => s.RoundId);

		List<RecoveredRoomRecord> recovered = new(claimedRooms.Count);
		foreach (ClaimedRoomRow room in claimedRooms)
		{
			RecoveredRoundRecord? currentRound = null;
			IReadOnlyList<RecoveredRoundSolve> solves = [];

			if (roundsByRoom.TryGetValue(room.RoomCode, out RecoveredRoundDbRow? roundRow))
			{
				currentRound = new RecoveredRoundRecord(
					roundRow.RoundId,
					roundRow.RoundNumber,
					roundRow.RevealSeed,
					ToNullableUtcOffset(roundRow.StartedAtUtc),
					ToNullableUtcOffset(roundRow.PausedAtUtc),
					roundRow.PausedDurationMs,
					roundRow.DriftAdjustmentMs,
					roundRow.LastKnownAudioOffsetMs,
					ToNullableUtcOffset(roundRow.EndedAtUtc),
					new SelectedTrack(
						roundRow.TrackId,
						roundRow.RawTitle,
						roundRow.CleanTitle,
						roundRow.ArtistName,
						roundRow.AlbumArtUrl,
						roundRow.ProviderType,
						roundRow.PlaybackUri,
						roundRow.StartOffsetMs,
						roundRow.DurationMs));

				solves = solvesByRound[roundRow.RoundId]
					.Select(s => new RecoveredRoundSolve(
						s.RoundId,
						s.PlayerSessionId,
						s.UserId,
						s.PointsAwarded,
						s.SolveTimeMs,
						ToUtcOffset(s.CreatedAtUtc)))
					.ToArray();
			}

			IReadOnlyList<RecoveredRoomPlayer> players = playersByRoom[room.RoomCode]
				.Select(p => new RecoveredRoomPlayer(
					p.PlayerSessionId,
					p.PublicPlayerId,
					p.UserId,
					p.DisplayName,
					p.TotalScore,
					p.IsConnected,
					ToUtcOffset(p.LastSeenUtc)))
				.ToArray();

			recovered.Add(new RecoveredRoomRecord(
				room.RoomCode,
				room.HostUserId,
				room.HostName,
				room.HostTokenHash,
				ParseRoomStatus(room.Status),
				room.CurrentRoundNumber,
				room.TotalRounds,
				room.OwnerInstanceId,
				ToUtcOffset(room.HeartbeatUtc),
				currentRound,
				players,
				solves));
		}

		return recovered;
	}

	private async Task ExecuteInTransactionAsync(string sql, object parameters, CancellationToken cancellationToken)
	{
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
		await connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction: transaction, cancellationToken: cancellationToken));
		await transaction.CommitAsync(cancellationToken);
	}

	private static RoomStatus ParseRoomStatus(string raw) =>
		Enum.TryParse(raw, ignoreCase: true, out RoomStatus parsed) && Enum.IsDefined(parsed)
			? parsed
			: RoomStatus.Lobby;

	private static DateTimeOffset ToUtcOffset(DateTime value) =>
		new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

	private static DateTimeOffset? ToNullableUtcOffset(DateTime? value) =>
		value.HasValue ? ToUtcOffset(value.Value) : null;
}

/// <summary>
/// In-memory fallback implementation of <see cref="IRoomStateStore"/> used when PostgreSQL is not configured
/// (e.g., local smoke runs and WebApplicationFactory integration tests).
/// </summary>
public sealed class InMemoryRoomStateStore : IRoomStateStore
{
	private sealed class RoomStateEntry
	{
		public required string RoomCode { get; init; }
		public required Guid HostUserId { get; init; }
		public required string HostTokenHash { get; set; }
		public required int TotalRounds { get; init; }
		public string OwnerInstanceId { get; set; } = string.Empty;
		public RoomStatus Status { get; set; } = RoomStatus.Lobby;
		public int CurrentRoundNumber { get; set; }
		public DateTimeOffset HeartbeatUtc { get; set; } = DateTimeOffset.UtcNow;
		public List<Guid> UsedTrackIds { get; } = [];
		public ConcurrentDictionary<string, bool> PlayerConnections { get; } = new(StringComparer.Ordinal);
	}

	private static readonly IReadOnlyList<SelectedTrack> DefaultDemoTracks =
	[
		new(
			Guid.Parse("00000000-0000-4000-8000-000000000001"),
			"Midnight Skyline (Radio Edit)",
			"Midnight Skyline",
			"Sample Quartet",
			null,
			"local",
			"/media/00000000-0000-4000-8000-000000000001",
			0,
			30000),
		new(
			Guid.Parse("00000000-0000-4000-8000-000000000002"),
			"Golden Hour Drive",
			"Golden Hour Drive",
			"The Neon Pines",
			null,
			"local",
			"/media/00000000-0000-4000-8000-000000000002",
			0,
			30000),
		new(
			Guid.Parse("00000000-0000-4000-8000-000000000003"),
			"Electric Harbor - Live",
			"Electric Harbor",
			"harborline",
			null,
			"local",
			"/media/00000000-0000-4000-8000-000000000003",
			0,
			30000),
		new(
			Guid.Parse("00000000-0000-4000-8000-000000000004"),
			"Paper Lanterns",
			"Paper Lanterns",
			"glass & cedar",
			null,
			"local",
			"/media/00000000-0000-4000-8000-000000000004",
			0,
			30000),
		new(
			Guid.Parse("00000000-0000-4000-8000-000000000005"),
			"Starlight Boulevard (2024 Remaster)",
			"Starlight Boulevard",
			"Echo Valley",
			null,
			"local",
			"/media/00000000-0000-4000-8000-000000000005",
			0,
			30000)
	];

	private readonly ConcurrentDictionary<string, RoomStateEntry> _rooms = new(StringComparer.Ordinal);
	private readonly Lock _tracksLock = new();
	private readonly List<SelectedTrack> _tracks;

	public InMemoryRoomStateStore(IEnumerable<SelectedTrack>? seedTracks = null)
	{
		_tracks = seedTracks is null ? [.. DefaultDemoTracks] : [.. seedTracks];
	}

	public void RegisterRoom(
		string roomCode,
		Guid hostUserId,
		string hostTokenHash,
		int totalRounds,
		string ownerInstanceId)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		_rooms[normalizedCode] = new RoomStateEntry
		{
			RoomCode = normalizedCode,
			HostUserId = hostUserId,
			HostTokenHash = hostTokenHash,
			TotalRounds = totalRounds,
			OwnerInstanceId = ownerInstanceId
		};
	}

	public void UpdateHostTokenHash(string roomCode, string hostTokenHash)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.HostTokenHash = hostTokenHash;
			}
		}
	}

	public void SetTracks(IEnumerable<SelectedTrack> tracks)
	{
		ArgumentNullException.ThrowIfNull(tracks);
		lock (_tracksLock)
		{
			_tracks.Clear();
			_tracks.AddRange(tracks);
		}
	}

	public Task<SelectedTrack> SelectNextTrackAsync(
		string roomCode,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room);
		return Task.FromResult(SelectTrackCore(room));
	}

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, cancellationToken);

	private Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		RoomStateEntry room = _rooms.GetOrAdd(normalizedCode, code => new RoomStateEntry
		{
			RoomCode = code,
			HostUserId = hostUserId,
			HostTokenHash = string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
			TotalRounds = 20
		});

		lock (room)
		{
			if (room.HostUserId != hostUserId ||
			    (verifyHostToken && !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash)))
			{
				throw new InvalidOperationException("Invalid host credentials for this room.");
			}

			if (room.Status == RoomStatus.Finished)
			{
				throw new InvalidOperationException($"Room '{normalizedCode}' has already finished.");
			}

			if (roundNumber < 1 || roundNumber > room.TotalRounds)
			{
				throw new InvalidOperationException($"Round number {roundNumber} is outside room total rounds (1..{room.TotalRounds}).");
			}

			SelectedTrack track = SelectTrackCore(room);
			room.UsedTrackIds.Add(track.TrackId);
			room.CurrentRoundNumber = roundNumber;
			room.Status = RoomStatus.Buffering;
			room.HeartbeatUtc = DateTimeOffset.UtcNow;

			int revealSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);
			return Task.FromResult(new StartedRoundRecord(
				Guid.NewGuid(),
				normalizedCode,
				roundNumber,
				room.TotalRounds,
				revealSeed,
				maskedInitial ?? string.Empty,
				track));
		}
	}

	public Task MarkPlaybackStartedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset startedAtUtc,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = startedAtUtc;
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, RoomStatus.Playing);
		return Task.CompletedTask;
	}

	public Task MarkRoundPausedAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset pausedAtUtc,
		int lastKnownAudioOffsetMs = 0,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = pausedAtUtc;
		_ = lastKnownAudioOffsetMs;
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, RoomStatus.Paused);
		return Task.CompletedTask;
	}

	public Task MarkRoundResumedAsync(
		string roomCode,
		Guid roundId,
		int pausedDurationMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = pausedDurationMs;
		_ = lastKnownAudioOffsetMs;
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, RoomStatus.Playing);
		return Task.CompletedTask;
	}

	public Task UpdatePlaybackOffsetAsync(
		string roomCode,
		Guid roundId,
		int driftAdjustmentMs,
		int lastKnownAudioOffsetMs,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = driftAdjustmentMs;
		_ = lastKnownAudioOffsetMs;
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.HeartbeatUtc = DateTimeOffset.UtcNow;
			}
		}

		return Task.CompletedTask;
	}

	public Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = endedAtUtc;
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, RoomStatus.RoundSummary);
		return Task.CompletedTask;
	}

	public Task FinishRoomAsync(
		string roomCode,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, RoomStatus.Finished);
		return Task.CompletedTask;
	}

	public Task UpdateHeartbeatAsync(
		string roomCode,
		string ownerInstanceId,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);

		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.OwnerInstanceId = ownerInstanceId.Trim();
				room.HeartbeatUtc = DateTimeOffset.UtcNow;
			}
		}

		return Task.CompletedTask;
	}

	public Task UpdateHeartbeatsAsync(
		IReadOnlyCollection<string> roomCodes,
		string ownerInstanceId,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(roomCodes);
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
		cancellationToken.ThrowIfCancellationRequested();

		foreach (string code in roomCodes)
		{
			string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(code);
			if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
			{
				lock (room)
				{
					room.OwnerInstanceId = ownerInstanceId.Trim();
					room.HeartbeatUtc = DateTimeOffset.UtcNow;
				}
			}
		}

		return Task.CompletedTask;
	}

	public Task UpdatePlayerConnectionAsync(
		string roomCode,
		string playerSessionId,
		bool isConnected,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		string normalizedSessionId = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			room.PlayerConnections[normalizedSessionId] = isConnected;
		}

		return Task.CompletedTask;
	}

	public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);
		_ = staleAfter;
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult<IReadOnlyList<RecoveredRoomRecord>>([]);
	}

	private void UpdateStatus(string roomCode, RoomStatus status)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.Status = status;
				room.HeartbeatUtc = DateTimeOffset.UtcNow;
			}
		}
	}

	private SelectedTrack SelectTrackCore(RoomStateEntry? room)
	{
		List<SelectedTrack> snapshot;
		lock (_tracksLock)
		{
			if (_tracks.Count == 0)
			{
				throw new InvalidOperationException("No active tracks are available.");
			}

			snapshot = [.. _tracks];
		}

		if (room is not null)
		{
			List<SelectedTrack> unused = snapshot.Where(t => !room.UsedTrackIds.Contains(t.TrackId)).ToList();
			if (unused.Count > 0)
			{
				return unused[RandomNumberGenerator.GetInt32(unused.Count)];
			}
		}

		return snapshot[RandomNumberGenerator.GetInt32(snapshot.Count)];
	}
}
