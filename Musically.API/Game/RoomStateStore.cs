using System.Collections.Concurrent;
using System.Security.Cryptography;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Music;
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
	DateTimeOffset CreatedAtUtc,
	string SolveTarget = RevealTargetWire.Title);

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
	IReadOnlyList<RecoveredRoundSolve> CurrentRoundSolves,
	string ProviderType = "local",
	string? ExternalPlaylistId = null,
	IReadOnlyList<Guid>? PlaylistTrackIds = null);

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

	Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, cancellationToken);

	Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default);

	Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, cancellationToken);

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

	Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		bool includeOwnedOnStartup,
		CancellationToken cancellationToken = default) =>
		ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, cancellationToken);
}

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomStateStore"/> using Dapper and <see cref="NpgsqlDataSource"/>.
/// </summary>
public sealed class PostgresRoomStateStore(NpgsqlDataSource dataSource) : IRoomStateStore
{
	private sealed class RoomLockRow
	{
		public string RoomCode { get; init; } = string.Empty;
		public Guid HostUserId { get; init; }
		public string HostTokenHash { get; init; } = string.Empty;
		public string Status { get; init; } = string.Empty;
		public int CurrentRoundNumber { get; init; }
		public int TotalRounds { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
	}

	private sealed class ClaimedRoomRow
	{
		public string RoomCode { get; init; } = string.Empty;
		public Guid HostUserId { get; init; }
		public string HostName { get; init; } = string.Empty;
		public string HostTokenHash { get; init; } = string.Empty;
		public string Status { get; init; } = string.Empty;
		public int CurrentRoundNumber { get; init; }
		public int TotalRounds { get; init; }
		public string OwnerInstanceId { get; init; } = string.Empty;
		public DateTime HeartbeatUtc { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
	}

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
		DateTime CreatedAtUtc,
		string SolveTarget);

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
		  AND t.provider_type = @ProviderType
		ORDER BY EXISTS (
		    SELECT 1
		    FROM rounds r
		    WHERE r.room_code = @RoomCode
		      AND r.track_id = t.track_id
		) ASC, random()
		LIMIT 1;
		""";

	private const string SelectNextTrackFromPlaylistSql = """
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
		  AND t.provider_type = @ProviderType
		  AND t.track_id = ANY(@AllowedTrackIds)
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

		string? providerType = await connection.QuerySingleOrDefaultAsync<string?>(
			new CommandDefinition(
				"SELECT provider_type FROM rooms WHERE room_code = @RoomCode;",
				new { RoomCode = normalizedCode },
				cancellationToken: cancellationToken));

		SelectedTrack? track = await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
			new CommandDefinition(
				SelectNextTrackSql,
				new
				{
					RoomCode = normalizedCode,
					ProviderType = string.IsNullOrWhiteSpace(providerType) ? "local" : providerType.Trim().ToLowerInvariant()
				},
				cancellationToken: cancellationToken));

		return track ?? throw new InvalidOperationException("No active tracks are available.");
	}

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, providerType: null, allowedTrackIds: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, providerType: null, allowedTrackIds: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

	private async Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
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
			    total_rounds AS TotalRounds,
			    provider_type AS ProviderType,
			    external_playlist_id AS ExternalPlaylistId,
			    playlist_track_ids AS PlaylistTrackIds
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

		string effectiveProvider = !string.IsNullOrWhiteSpace(room.ProviderType)
			? room.ProviderType.Trim().ToLowerInvariant()
			: (!string.IsNullOrWhiteSpace(providerType) ? providerType.Trim().ToLowerInvariant() : "local");

		Guid[]? allowedArray = allowedTrackIds is { Count: > 0 }
			? allowedTrackIds.Distinct().ToArray()
			: (room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null);

		SelectedTrack? track = allowedArray is { Length: > 0 }
			? await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
				new CommandDefinition(
					SelectNextTrackFromPlaylistSql,
					new { RoomCode = normalizedCode, ProviderType = effectiveProvider, AllowedTrackIds = allowedArray },
					transaction: transaction,
					cancellationToken: cancellationToken))
			: await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
				new CommandDefinition(
					SelectNextTrackSql,
					new { RoomCode = normalizedCode, ProviderType = effectiveProvider },
					transaction: transaction,
					cancellationToken: cancellationToken));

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

	public Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		CancellationToken cancellationToken = default) =>
		ClaimAbandonedActiveRoomsAsync(ownerInstanceId, staleAfter, includeOwnedOnStartup: false, cancellationToken);

	public async Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAbandonedActiveRoomsAsync(
		string ownerInstanceId,
		TimeSpan staleAfter,
		bool includeOwnedOnStartup,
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
			      AND (heartbeat_utc < now() - (@StaleAfterMs * interval '1 millisecond')
			           OR (@IncludeOwnedOnStartup = true AND owner_instance_id = @OwnerInstanceId))
			    RETURNING
			        room_code AS RoomCode,
			        host_user_id AS HostUserId,
			        host_name AS HostName,
			        host_token_hash AS HostTokenHash,
			        status AS Status,
			        current_round_number AS CurrentRoundNumber,
			        total_rounds AS TotalRounds,
			        owner_instance_id AS OwnerInstanceId,
			        heartbeat_utc AS HeartbeatUtc,
			        provider_type AS ProviderType,
			        external_playlist_id AS ExternalPlaylistId,
			        playlist_track_ids AS PlaylistTrackIds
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
			    HeartbeatUtc,
			    ProviderType,
			    ExternalPlaylistId,
			    PlaylistTrackIds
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
					StaleAfterMs = staleAfterMs,
					IncludeOwnedOnStartup = includeOwnedOnStartup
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
				    created_at_utc AS CreatedAtUtc,
				    solve_target AS SolveTarget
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
						ToUtcOffset(s.CreatedAtUtc),
						s.SolveTarget))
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
				solves,
				string.IsNullOrWhiteSpace(room.ProviderType) ? "local" : room.ProviderType,
				room.ExternalPlaylistId,
				room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null));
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
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public IReadOnlyList<SelectedTrack>? PlaylistTracks { get; init; }
		public RoomStatus Status { get; set; } = RoomStatus.Lobby;
		public int CurrentRoundNumber { get; set; }
		public DateTimeOffset HeartbeatUtc { get; set; } = DateTimeOffset.UtcNow;
		public List<Guid> UsedTrackIds { get; } = [];
		public ConcurrentDictionary<string, bool> PlayerConnections { get; } = new(StringComparer.Ordinal);
	}

	private readonly ConcurrentDictionary<string, RoomStateEntry> _rooms = new(StringComparer.Ordinal);
	private readonly Lock _tracksLock = new();
	private readonly List<CatalogTrackRecord> _tracks;

	public InMemoryRoomStateStore(IEnumerable<SelectedTrack>? seedTracks = null)
	{
		_tracks = seedTracks is null
			? [.. LocalDemoTrackCatalog.Tracks]
			: seedTracks.Select(ToCatalogRecord).ToList();
	}

	public void RegisterRoom(
		string roomCode,
		Guid hostUserId,
		string hostTokenHash,
		int totalRounds,
		string ownerInstanceId,
		string providerType = "local",
		string? externalPlaylistId = null,
		IReadOnlyList<SelectedTrack>? playlistTracks = null)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
			? "local"
			: providerType.Trim().ToLowerInvariant();
		_rooms[normalizedCode] = new RoomStateEntry
		{
			RoomCode = normalizedCode,
			HostUserId = hostUserId,
			HostTokenHash = hostTokenHash,
			TotalRounds = totalRounds,
			OwnerInstanceId = ownerInstanceId,
			ProviderType = normalizedProvider,
			ExternalPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId) ? null : externalPlaylistId.Trim(),
			PlaylistTracks = playlistTracks is { Count: > 0 } ? [.. playlistTracks] : null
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
			_tracks.AddRange(tracks.Select(ToCatalogRecord));
		}
	}

	internal IReadOnlyList<CatalogTrackRecord> GetCatalogSnapshot(string? providerType, bool? isActive)
	{
		string? normalizedProvider = string.IsNullOrWhiteSpace(providerType)
			? null
			: providerType.Trim().ToLowerInvariant();

		lock (_tracksLock)
		{
			return _tracks
				.Where(t =>
					(normalizedProvider is null || string.Equals(t.ProviderType, normalizedProvider, StringComparison.OrdinalIgnoreCase)) &&
					(!isActive.HasValue || t.IsActive == isActive.Value))
				.OrderBy(t => t.CreatedAtUtc)
				.ThenBy(t => t.TrackId)
				.ToArray();
		}
	}

	internal CatalogTrackRecord? GetCatalogTrack(Guid trackId)
	{
		lock (_tracksLock)
		{
			return _tracks.FirstOrDefault(t => t.TrackId == trackId);
		}
	}

	internal bool TryAddCatalogTrack(CatalogTrackRecord track)
	{
		lock (_tracksLock)
		{
			if (!string.IsNullOrWhiteSpace(track.ExternalTrackId) &&
			    _tracks.Any(t =>
				    string.Equals(t.ProviderType, track.ProviderType, StringComparison.OrdinalIgnoreCase) &&
				    string.Equals(t.ExternalTrackId, track.ExternalTrackId, StringComparison.Ordinal)))
			{
				return false;
			}

			if (_tracks.Any(t => t.TrackId == track.TrackId))
			{
				return false;
			}

			_tracks.Add(track);
			return true;
		}
	}

	internal CatalogTrackRecord? UpdateCatalogTrack(Guid trackId, Func<CatalogTrackRecord, CatalogTrackRecord> updater)
	{
		lock (_tracksLock)
		{
			int index = _tracks.FindIndex(t => t.TrackId == trackId);
			if (index < 0)
			{
				return null;
			}

			CatalogTrackRecord updated = updater(_tracks[index]);
			_tracks[index] = updated;
			return updated;
		}
	}

	internal bool RemoveCatalogTrack(Guid trackId)
	{
		lock (_tracksLock)
		{
			int index = _tracks.FindIndex(t => t.TrackId == trackId);
			if (index < 0)
			{
				return false;
			}

			_tracks.RemoveAt(index);
			return true;
		}
	}

	internal bool IsTrackReferencedByAnyRoom(Guid trackId)
	{
		foreach (RoomStateEntry room in _rooms.Values)
		{
			lock (room)
			{
				if (room.UsedTrackIds.Contains(trackId))
				{
					return true;
				}
			}
		}

		return false;
	}

	internal CatalogTrackRecord UpsertExternalCatalogTrack(
		string providerType,
		string externalTrackId,
		string rawTitle,
		string cleanTitle,
		string artistName,
		string? albumArtUrl,
		int startOffsetMs,
		int durationMs)
	{
		lock (_tracksLock)
		{
			int index = _tracks.FindIndex(t =>
				string.Equals(t.ProviderType, providerType, StringComparison.OrdinalIgnoreCase) &&
				string.Equals(t.ExternalTrackId, externalTrackId, StringComparison.Ordinal));

			if (index >= 0)
			{
				CatalogTrackRecord existing = _tracks[index];
				CatalogTrackRecord updated = existing with
				{
					RawTitle = rawTitle,
					CleanTitle = cleanTitle,
					ArtistName = artistName,
					AlbumArtUrl = albumArtUrl,
					AudioUrl = null,
					StartOffsetMs = startOffsetMs,
					DurationMs = durationMs,
					IsActive = true
				};
				_tracks[index] = updated;
				return updated;
			}

			CatalogTrackRecord created = new(
				Guid.NewGuid(),
				providerType,
				externalTrackId,
				rawTitle,
				cleanTitle,
				artistName,
				albumArtUrl,
				null,
				startOffsetMs,
				durationMs,
				true,
				DateTimeOffset.UtcNow);
			_tracks.Add(created);
			return created;
		}
	}

	internal void SeedMissingLocalDemoTracks(IReadOnlyList<CatalogTrackRecord> demoTracks)
	{
		lock (_tracksLock)
		{
			foreach (CatalogTrackRecord demo in demoTracks)
			{
				int existingIdx = _tracks.FindIndex(t =>
					t.TrackId == demo.TrackId ||
					(!string.IsNullOrWhiteSpace(demo.ExternalTrackId) &&
					 string.Equals(t.ProviderType, demo.ProviderType, StringComparison.OrdinalIgnoreCase) &&
					 string.Equals(t.ExternalTrackId, demo.ExternalTrackId, StringComparison.Ordinal)));

				if (existingIdx < 0)
				{
					_tracks.Add(demo);
				}
				else if (_tracks[existingIdx].TrackId == demo.TrackId &&
				         (_tracks[existingIdx].StartOffsetMs != demo.StartOffsetMs ||
				          _tracks[existingIdx].DurationMs != demo.DurationMs))
				{
					_tracks[existingIdx] = _tracks[existingIdx] with
					{
						StartOffsetMs = demo.StartOffsetMs,
						DurationMs = demo.DurationMs
					};
				}
			}
		}
	}

	private static CatalogTrackRecord ToCatalogRecord(SelectedTrack track) =>
		new(
			track.TrackId,
			string.IsNullOrWhiteSpace(track.ProviderType) ? "local" : track.ProviderType.Trim().ToLowerInvariant(),
			string.Equals(track.ProviderType, "local", StringComparison.OrdinalIgnoreCase) ? null : track.PlaybackUri,
			track.RawTitle,
			track.CleanTitle,
			track.ArtistName,
			track.AlbumArtUrl,
			string.Equals(track.ProviderType, "local", StringComparison.OrdinalIgnoreCase) ? track.PlaybackUri : null,
			Math.Max(0, track.StartOffsetMs),
			Math.Max(1, track.DurationMs),
			true,
			DateTimeOffset.UtcNow);

	public Task<SelectedTrack> SelectNextTrackAsync(
		string roomCode,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room);
		return Task.FromResult(SelectTrackCore(room, providerTypeOverride: null, allowedTrackIds: null));
	}

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, providerType: null, allowedTrackIds: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, providerType: null, allowedTrackIds: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, maskedInitial, providerType, allowedTrackIds, cancellationToken);

	private Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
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

			SelectedTrack track = SelectTrackCore(room, providerType, allowedTrackIds);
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

	private SelectedTrack SelectTrackCore(
		RoomStateEntry? room,
		string? providerTypeOverride,
		IReadOnlyCollection<Guid>? allowedTrackIds)
	{
		if (room?.PlaylistTracks is { Count: > 0 } playlistTracks)
		{
			List<SelectedTrack> unusedPlaylist = playlistTracks
				.Where(t => !room.UsedTrackIds.Contains(t.TrackId))
				.ToList();
			if (unusedPlaylist.Count > 0)
			{
				return unusedPlaylist[RandomNumberGenerator.GetInt32(unusedPlaylist.Count)];
			}

			return playlistTracks[RandomNumberGenerator.GetInt32(playlistTracks.Count)];
		}

		string effectiveProvider = !string.IsNullOrWhiteSpace(room?.ProviderType) &&
			(!string.Equals(room.ProviderType, "local", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(providerTypeOverride))
			? room.ProviderType.Trim().ToLowerInvariant()
			: (!string.IsNullOrWhiteSpace(providerTypeOverride) ? providerTypeOverride.Trim().ToLowerInvariant() : "local");

		HashSet<Guid>? allowedSet = allowedTrackIds is { Count: > 0 }
			? [.. allowedTrackIds]
			: null;

		List<SelectedTrack> snapshot;
		lock (_tracksLock)
		{
			snapshot = _tracks
				.Where(t =>
					t.IsActive &&
					string.Equals(t.ProviderType, effectiveProvider, StringComparison.OrdinalIgnoreCase) &&
					(allowedSet is null || allowedSet.Contains(t.TrackId)))
				.Select(t => new SelectedTrack(
					t.TrackId,
					t.RawTitle,
					t.CleanTitle,
					t.ArtistName,
					t.AlbumArtUrl,
					t.ProviderType,
					!string.IsNullOrWhiteSpace(t.AudioUrl) ? t.AudioUrl : t.ExternalTrackId ?? string.Empty,
					t.StartOffsetMs,
					t.DurationMs))
				.ToList();
		}

		if (snapshot.Count == 0)
		{
			throw new InvalidOperationException($"No active tracks are available for provider '{effectiveProvider}'.");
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
