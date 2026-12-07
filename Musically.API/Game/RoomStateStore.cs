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
	SelectedTrack Track,
	int GameRoundNumber = 0,
	int SongNumber = 0,
	int EffectiveSongsInRound = 1);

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
	SelectedTrack Track,
	int GameRoundNumber = 0,
	int SongNumber = 0);

public sealed record RecoveredRoomPlayer(
	string PlayerSessionId,
	Guid PublicPlayerId,
	Guid? UserId,
	string DisplayName,
	int TotalScore,
	bool IsConnected,
	DateTimeOffset LastSeenUtc,
	int CurrentRoundScore = 0,
	int CurrentSongScore = 0,
	int LastSongPoints = 0);

public sealed record RecoveredRoundSolve(
	Guid RoundId,
	string PlayerSessionId,
	Guid? UserId,
	int PointsAwarded,
	int SolveTimeMs,
	DateTimeOffset CreatedAtUtc,
	string SolveTarget = RevealTargetWire.Title);

public sealed record RecoveredRoundPlayerScore(
	int GameRoundNumber,
	string PlayerSessionId,
	int RoundScore,
	int GamePointsAwarded);

public sealed record RecoveredKickedPlayer(
	string PlayerSessionId,
	Guid PublicPlayerId,
	Guid? UserId);

public sealed record ScoreAdjustmentPersistenceRequest(
	string RoomCode,
	string TargetPlayerSessionId,
	Guid TargetPublicPlayerId,
	int GameRoundNumber,
	int DeltaPoints,
	int ResultingRoundScore,
	string? Reason,
	Guid AdjustedByUserId,
	bool UpdateActiveRoundScore,
	bool PersistRoundSummaryScores,
	IReadOnlyList<PlayerScoreSnapshotRecord> AllPlayerScores);

public sealed record KickPlayerPersistenceRequest(
	string RoomCode,
	string TargetPlayerSessionId,
	Guid TargetPublicPlayerId,
	Guid? TargetUserId,
	string TargetDisplayName,
	Guid KickedByUserId,
	string? Reason,
	IReadOnlyList<int> RecomputedCompletedRounds,
	IReadOnlyList<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> RemainingRoundSnapshots,
	IReadOnlyList<(string PlayerSessionId, int TotalScore)> RemainingTotalScores);

public sealed record PlayerScoreSnapshotRecord(
	string PlayerSessionId,
	int CurrentSongScore,
	int CurrentRoundScore,
	int LastSongPoints,
	int TotalScore,
	int GamePointsAwarded);

public sealed record CompleteRoundPersistenceOptions(
	RoomStatus NextRoomStatus,
	int GameRoundNumber,
	int SongNumber,
	bool PersistRoundSummaryScores,
	IReadOnlyList<PlayerScoreSnapshotRecord>? PlayerScores = null);

public sealed record RoomOptionsPersistenceRequest(
	string RoomCode,
	ScoringMode ScoringMode,
	bool EndSongEarlyEnabled,
	bool AutoAdvanceEnabled,
	int SummaryDurationMs,
	int ScoreboardRevealIntervalMs);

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
	IReadOnlyList<Guid>? PlaylistTrackIds = null,
	int SongsPerRound = 1,
	ScoringMode ScoringMode = ScoringMode.Absolute,
	int CurrentGameRoundNumber = 0,
	int CurrentSongNumber = 0,
	IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
	IReadOnlyList<RecoveredRoundPlayerScore>? RoundPlayerScores = null,
	string? DisplayTokenHash = null,
	IReadOnlyList<RecoveredKickedPlayer>? KickedPlayers = null,
	bool EndSongEarlyEnabled = true,
	bool AutoAdvanceEnabled = false,
	int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
	int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);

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

	Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		string.IsNullOrWhiteSpace(providerType) && allowedTrackIds is null
			? StartRoundAsync(roomCode, hostUserId, hostToken, roundNumber, maskedInitial, cancellationToken)
			: StartRoundAsync(
				roomCode,
				hostUserId,
				hostToken,
				roundNumber,
				maskedInitial,
				providerType ?? "local",
				allowedTrackIds,
				cancellationToken);

	Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundAsync(
			roomCode,
			hostUserId,
			hostToken,
			roundNumber,
			gameRoundNumber,
			songNumber,
			maskedInitial,
			providerType,
			allowedTrackIds,
			cancellationToken);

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

	Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		string.IsNullOrWhiteSpace(providerType) && allowedTrackIds is null
			? StartRoundForAutoAdvanceAsync(roomCode, hostUserId, roundNumber, maskedInitial, cancellationToken)
			: StartRoundForAutoAdvanceAsync(
				roomCode,
				hostUserId,
				roundNumber,
				maskedInitial,
				providerType ?? "local",
				allowedTrackIds,
				cancellationToken);

	Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundForAutoAdvanceAsync(
			roomCode,
			hostUserId,
			roundNumber,
			gameRoundNumber,
			songNumber,
			maskedInitial,
			providerType,
			allowedTrackIds,
			cancellationToken);

	Task UpdateRoundPlanConfigAsync(
		string roomCode,
		RoomRoundPlanSpec updatedPlan,
		CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
		IReadOnlyCollection<Guid> trackIds,
		CancellationToken cancellationToken = default) =>
		Task.FromResult<IReadOnlyList<SelectedTrack>>([]);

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

	Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CompleteRoundPersistenceOptions options,
		CancellationToken cancellationToken = default) =>
		CompleteRoundAsync(roomCode, roundId, endedAtUtc, cancellationToken);

	Task FinishRoomAsync(
		string roomCode,
		CancellationToken cancellationToken = default);

	Task UpdateHeartbeatAsync(
		string roomCode,
		string ownerInstanceId,
		CancellationToken cancellationToken = default);

	Task UpdateDisplayTokenHashAsync(
		string roomCode,
		string displayTokenHash,
		CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	Task UpdateRoomOptionsAsync(
		RoomOptionsPersistenceRequest options,
		CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	Task PersistScoreAdjustmentAsync(
		ScoreAdjustmentPersistenceRequest request,
		CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

	Task PersistPlayerKickAsync(
		KickPlayerPersistenceRequest request,
		CancellationToken cancellationToken = default) =>
		Task.CompletedTask;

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
		public int SongsPerRound { get; init; } = 1;
		public string ScoringMode { get; init; } = nameof(Contracts.ScoringMode.Absolute);
		public int CurrentGameRoundNumber { get; init; }
		public int CurrentSongNumber { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
		public bool EndSongEarlyEnabled { get; init; } = true;
		public bool AutoAdvanceEnabled { get; init; }
		public int SummaryDurationMs { get; init; } = RoomRuntimeState.DefaultSummaryDurationMs;
		public int ScoreboardRevealIntervalMs { get; init; } = ScoreCalculator.DefaultRevealStepIntervalMs;
	}

	private sealed class RoundConfigLockRow
	{
		public int GameRoundNumber { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public string? PlaylistName { get; init; }
		public int ConfiguredSongsCount { get; init; }
		public int EffectiveSongsCount { get; init; }
		public bool IsCappedToPlaylist { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
		public Guid[]? QueuedTrackIds { get; init; }
	}

	private sealed class ClaimedRoomRow
	{
		public string RoomCode { get; init; } = string.Empty;
		public Guid HostUserId { get; init; }
		public string HostName { get; init; } = string.Empty;
		public string HostTokenHash { get; init; } = string.Empty;
		public string? DisplayTokenHash { get; init; }
		public string Status { get; init; } = string.Empty;
		public int CurrentRoundNumber { get; init; }
		public int TotalRounds { get; init; }
		public int SongsPerRound { get; init; } = 1;
		public string ScoringMode { get; init; } = nameof(Contracts.ScoringMode.Absolute);
		public int CurrentGameRoundNumber { get; init; }
		public int CurrentSongNumber { get; init; }
		public string OwnerInstanceId { get; init; } = string.Empty;
		public DateTime HeartbeatUtc { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
		public bool EndSongEarlyEnabled { get; init; } = true;
		public bool AutoAdvanceEnabled { get; init; }
		public int SummaryDurationMs { get; init; } = RoomRuntimeState.DefaultSummaryDurationMs;
		public int ScoreboardRevealIntervalMs { get; init; } = ScoreCalculator.DefaultRevealStepIntervalMs;
	}

	private sealed record RecoveredRoundDbRow(
		Guid RoundId,
		string RoomCode,
		int RoundNumber,
		int GameRoundNumber,
		int SongNumber,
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
		int CurrentRoundScore,
		int CurrentSongScore,
		int LastSongPoints,
		bool IsConnected,
		DateTime LastSeenUtc);

	private sealed class RecoveredRoundConfigDbRow
	{
		public string RoomCode { get; init; } = string.Empty;
		public int GameRoundNumber { get; init; }
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public string? PlaylistName { get; init; }
		public int ConfiguredSongsCount { get; init; }
		public int EffectiveSongsCount { get; init; }
		public bool IsCappedToPlaylist { get; init; }
		public Guid[]? PlaylistTrackIds { get; init; }
		public Guid[]? QueuedTrackIds { get; init; }
	}

	private sealed record RecoveredRoundPlayerScoreDbRow(
		string RoomCode,
		int GameRoundNumber,
		string PlayerSessionId,
		int RoundScore,
		int GamePointsAwarded);

	private sealed record RecoveredKickedPlayerDbRow(
		string RoomCode,
		string PlayerSessionId,
		Guid PublicPlayerId,
		Guid? UserId);

	private sealed record RecoveredSolveDbRow(
		Guid RoundId,
		string PlayerSessionId,
		Guid? UserId,
		int PointsAwarded,
		int SolveTimeMs,
		DateTime CreatedAtUtc,
		string SolveTarget);

	private const string SelectTrackByIdSql = """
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
		WHERE t.track_id = @TrackId
		  AND t.is_active = true
		LIMIT 1;
		""";

	private const string SelectTracksByIdsSql = """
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
		WHERE t.track_id = ANY(@TrackIds);
		""";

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
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);

	public async Task UpdateRoundPlanConfigAsync(
		string roomCode,
		RoomRoundPlanSpec updatedPlan,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(updatedPlan);
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string sql = """
			INSERT INTO game_round_configs (
			    room_code, game_round_number, provider_type, external_playlist_id,
			    playlist_name, configured_songs_count, effective_songs_count,
			    is_capped_to_playlist, playlist_track_ids, queued_track_ids
			) VALUES (
			    @RoomCode, @GameRoundNumber, @ProviderType, @ExternalPlaylistId,
			    @PlaylistName, @ConfiguredSongsCount, @EffectiveSongsCount,
			    @IsCappedToPlaylist, @PlaylistTrackIds, @QueuedTrackIds
			)
			ON CONFLICT (room_code, game_round_number) DO UPDATE
			SET provider_type = EXCLUDED.provider_type,
			    external_playlist_id = EXCLUDED.external_playlist_id,
			    playlist_name = EXCLUDED.playlist_name,
			    configured_songs_count = EXCLUDED.configured_songs_count,
			    effective_songs_count = EXCLUDED.effective_songs_count,
			    is_capped_to_playlist = EXCLUDED.is_capped_to_playlist,
			    playlist_track_ids = EXCLUDED.playlist_track_ids,
			    queued_track_ids = EXCLUDED.queued_track_ids;
			""";

		await ExecuteInTransactionAsync(
			sql,
			new
			{
				RoomCode = normalizedCode,
				updatedPlan.GameRoundNumber,
				ProviderType = string.IsNullOrWhiteSpace(updatedPlan.ProviderType)
					? "local"
					: updatedPlan.ProviderType.Trim().ToLowerInvariant(),
				ExternalPlaylistId = string.IsNullOrWhiteSpace(updatedPlan.ExternalPlaylistId)
					? null
					: updatedPlan.ExternalPlaylistId.Trim(),
				PlaylistName = string.IsNullOrWhiteSpace(updatedPlan.PlaylistName)
					? null
					: updatedPlan.PlaylistName.Trim(),
				updatedPlan.ConfiguredSongsCount,
				updatedPlan.EffectiveSongsCount,
				updatedPlan.IsCappedToPlaylist,
				PlaylistTrackIds = updatedPlan.PlaylistTrackIds is { Count: > 0 }
					? updatedPlan.PlaylistTrackIds.Distinct().ToArray()
					: null,
				QueuedTrackIds = updatedPlan.QueuedTrackIds is { Count: > 0 }
					? updatedPlan.QueuedTrackIds.ToArray()
					: null
			},
			cancellationToken);
	}

	public async Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
		IReadOnlyCollection<Guid> trackIds,
		CancellationToken cancellationToken = default)
	{
		if (trackIds is null || trackIds.Count == 0)
		{
			return [];
		}

		Guid[] distinctIds = trackIds.Distinct().ToArray();
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		IEnumerable<SelectedTrack> rows = await connection.QueryAsync<SelectedTrack>(
			new CommandDefinition(SelectTracksByIdsSql, new { TrackIds = distinctIds }, cancellationToken: cancellationToken));
		return rows.ToArray();
	}

	private async Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		int requestedGameRoundNumber,
		int requestedSongNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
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
			    songs_per_round AS SongsPerRound,
			    scoring_mode AS ScoringMode,
			    current_game_round_number AS CurrentGameRoundNumber,
			    current_song_number AS CurrentSongNumber,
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

		int songsPerRound = Math.Max(1, room.SongsPerRound);
		int gameRoundNumber = requestedGameRoundNumber > 0
			? requestedGameRoundNumber
			: (songsPerRound <= 1
				? roundNumber
				: ((Math.Max(1, roundNumber) - 1) / songsPerRound) + 1);
		int songNumber = requestedSongNumber > 0
			? requestedSongNumber
			: (songsPerRound <= 1
				? 1
				: ((Math.Max(1, roundNumber) - 1) % songsPerRound) + 1);

		if (gameRoundNumber < 1 || gameRoundNumber > room.TotalRounds)
		{
			throw new InvalidOperationException($"Game round number {gameRoundNumber} is outside room total rounds (1..{room.TotalRounds}).");
		}

		const string loadRoundConfigSql = """
			SELECT
			    game_round_number AS GameRoundNumber,
			    provider_type AS ProviderType,
			    external_playlist_id AS ExternalPlaylistId,
			    playlist_name AS PlaylistName,
			    configured_songs_count AS ConfiguredSongsCount,
			    effective_songs_count AS EffectiveSongsCount,
			    is_capped_to_playlist AS IsCappedToPlaylist,
			    playlist_track_ids AS PlaylistTrackIds,
			    queued_track_ids AS QueuedTrackIds
			FROM game_round_configs
			WHERE room_code = @RoomCode
			  AND game_round_number = @GameRoundNumber
			LIMIT 1;
			""";

		RoundConfigLockRow? roundConfig = await connection.QuerySingleOrDefaultAsync<RoundConfigLockRow>(
			new CommandDefinition(
				loadRoundConfigSql,
				new { RoomCode = normalizedCode, GameRoundNumber = gameRoundNumber },
				transaction: transaction,
				cancellationToken: cancellationToken));

		int effectiveSongsInRound = Math.Max(1, roundConfig?.EffectiveSongsCount ?? songsPerRound);
		if (songNumber < 1 || songNumber > effectiveSongsInRound)
		{
			throw new InvalidOperationException($"Song number {songNumber} is outside round {gameRoundNumber} songs (1..{effectiveSongsInRound}).");
		}

		string effectiveProvider = !string.IsNullOrWhiteSpace(providerType)
			? providerType.Trim().ToLowerInvariant()
			: (!string.IsNullOrWhiteSpace(roundConfig?.ProviderType)
				? roundConfig.ProviderType.Trim().ToLowerInvariant()
				: (!string.IsNullOrWhiteSpace(room.ProviderType) ? room.ProviderType.Trim().ToLowerInvariant() : "local"));

		Guid[]? allowedArray = allowedTrackIds is { Count: > 0 }
			? allowedTrackIds.Distinct().ToArray()
			: (roundConfig?.PlaylistTrackIds is { Length: > 0 }
				? roundConfig.PlaylistTrackIds
				: (room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null));

		Guid? resolvedPreferredId = preferredTrackId;
		if (!resolvedPreferredId.HasValue &&
		    roundConfig?.QueuedTrackIds is { Length: > 0 } queuedIds &&
		    songNumber - 1 >= 0 &&
		    songNumber - 1 < queuedIds.Length)
		{
			resolvedPreferredId = queuedIds[songNumber - 1];
		}

		SelectedTrack? track = null;
		if (resolvedPreferredId.HasValue)
		{
			track = await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
				new CommandDefinition(
					SelectTrackByIdSql,
					new { TrackId = resolvedPreferredId.Value },
					transaction: transaction,
					cancellationToken: cancellationToken));
		}

		if (track is null)
		{
			track = allowedArray is { Length: > 0 }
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
		}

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
			    game_round_number,
			    song_number,
			    track_id,
			    reveal_seed
			) VALUES (
			    @RoundId,
			    @RoomCode,
			    @RoundNumber,
			    @GameRoundNumber,
			    @SongNumber,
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
					GameRoundNumber = gameRoundNumber,
					SongNumber = songNumber,
					track.TrackId,
					RevealSeed = revealSeed
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		const string updateRoomSql = """
			UPDATE rooms
			SET current_round_number = @RoundNumber,
			    current_game_round_number = @GameRoundNumber,
			    current_song_number = @SongNumber,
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
					GameRoundNumber = gameRoundNumber,
					SongNumber = songNumber,
					Status = nameof(RoomStatus.Buffering)
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		string resetPlayerRoundSql = songNumber == 1
			? """
			UPDATE room_players
			SET current_round_score = 0,
			    current_song_score = 0,
			    last_song_points = NULL
			WHERE room_code = @RoomCode;
			"""
			: """
			UPDATE room_players
			SET current_song_score = 0,
			    last_song_points = NULL
			WHERE room_code = @RoomCode;
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				resetPlayerRoundSql,
				new { RoomCode = normalizedCode },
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
			track,
			gameRoundNumber,
			songNumber,
			effectiveSongsInRound);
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

	public Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CancellationToken cancellationToken = default) =>
		CompleteRoundAsync(
			roomCode,
			roundId,
			endedAtUtc,
			new CompleteRoundPersistenceOptions(RoomStatus.RoundSummary, 0, 0, PersistRoundSummaryScores: false),
			cancellationToken);

	public async Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CompleteRoundPersistenceOptions options,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		const string updateRoundAndRoomSql = """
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

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

		await connection.ExecuteAsync(
			new CommandDefinition(
				updateRoundAndRoomSql,
				new
				{
					RoomCode = normalizedCode,
					RoundId = roundId,
					EndedAtUtc = endedAtUtc.UtcDateTime,
					Status = options.NextRoomStatus.ToString()
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		if (options.PlayerScores is { Count: > 0 } scores)
		{
			const string updatePlayerSql = """
				UPDATE room_players
				SET current_song_score = @CurrentSongScore,
				    current_round_score = @CurrentRoundScore,
				    last_song_points = @LastSongPoints,
				    total_score = @TotalScore
				WHERE room_code = @RoomCode
				  AND player_session_id = @PlayerSessionId;
				""";

			foreach (PlayerScoreSnapshotRecord score in scores)
			{
				await connection.ExecuteAsync(
					new CommandDefinition(
						updatePlayerSql,
						new
						{
							RoomCode = normalizedCode,
							score.PlayerSessionId,
							score.CurrentSongScore,
							score.CurrentRoundScore,
							score.LastSongPoints,
							score.TotalScore
						},
						transaction: transaction,
						cancellationToken: cancellationToken));
			}

			if (options.PersistRoundSummaryScores && options.GameRoundNumber > 0)
			{
				const string upsertRoundPlayerScoreSql = """
					INSERT INTO game_round_player_scores (
					    room_code, game_round_number, player_session_id, round_score, game_points_awarded
					) VALUES (
					    @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
					)
					ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
					SET round_score = EXCLUDED.round_score,
					    game_points_awarded = EXCLUDED.game_points_awarded;
					""";

				foreach (PlayerScoreSnapshotRecord score in scores)
				{
					await connection.ExecuteAsync(
						new CommandDefinition(
							upsertRoundPlayerScoreSql,
							new
							{
								RoomCode = normalizedCode,
								options.GameRoundNumber,
								score.PlayerSessionId,
								RoundScore = score.CurrentRoundScore,
								score.GamePointsAwarded
							},
							transaction: transaction,
							cancellationToken: cancellationToken));
				}
			}
		}

		await transaction.CommitAsync(cancellationToken);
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

	public async Task UpdateDisplayTokenHashAsync(
		string roomCode,
		string displayTokenHash,
		CancellationToken cancellationToken = default)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		ArgumentException.ThrowIfNullOrWhiteSpace(displayTokenHash);

		const string sql = """
			UPDATE rooms
			SET display_token_hash = @DisplayTokenHash,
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
					DisplayTokenHash = displayTokenHash
				},
				cancellationToken: cancellationToken));
	}

	public async Task UpdateRoomOptionsAsync(
		RoomOptionsPersistenceRequest options,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(options);
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(options.RoomCode);

		const string sql = """
			UPDATE rooms
			SET scoring_mode = @ScoringMode,
			    end_song_early_enabled = @EndSongEarlyEnabled,
			    auto_advance_enabled = @AutoAdvanceEnabled,
			    summary_duration_ms = @SummaryDurationMs,
			    scoreboard_reveal_interval_ms = @ScoreboardRevealIntervalMs,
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
					ScoringMode = options.ScoringMode.ToString(),
					options.EndSongEarlyEnabled,
					options.AutoAdvanceEnabled,
					SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(options.SummaryDurationMs),
					ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs)
				},
				cancellationToken: cancellationToken));
	}

	public async Task PersistScoreAdjustmentAsync(
		ScoreAdjustmentPersistenceRequest request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(request.RoomCode);

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

		const string insertAuditSql = """
			INSERT INTO room_score_adjustments (
			    room_code, player_session_id, public_player_id, game_round_number,
			    delta_points, resulting_round_score, reason, adjusted_by_user_id
			) VALUES (
			    @RoomCode, @PlayerSessionId, @PublicPlayerId, @GameRoundNumber,
			    @DeltaPoints, @ResultingRoundScore, @Reason, @AdjustedByUserId
			);
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				insertAuditSql,
				new
				{
					RoomCode = normalizedCode,
					PlayerSessionId = request.TargetPlayerSessionId,
					PublicPlayerId = request.TargetPublicPlayerId,
					request.GameRoundNumber,
					request.DeltaPoints,
					request.ResultingRoundScore,
					request.Reason,
					request.AdjustedByUserId
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		if (request.UpdateActiveRoundScore)
		{
			const string updateActiveRoundSql = """
				UPDATE room_players
				SET current_round_score = @ResultingRoundScore,
				    last_seen_utc = now()
				WHERE room_code = @RoomCode
				  AND player_session_id = @PlayerSessionId;
				""";

			await connection.ExecuteAsync(
				new CommandDefinition(
					updateActiveRoundSql,
					new
					{
						RoomCode = normalizedCode,
						PlayerSessionId = request.TargetPlayerSessionId,
						request.ResultingRoundScore
					},
					transaction: transaction,
					cancellationToken: cancellationToken));
		}

		const string updateTotalSql = """
			UPDATE room_players
			SET total_score = @TotalScore
			WHERE room_code = @RoomCode
			  AND player_session_id = @PlayerSessionId;
			""";

		const string upsertRoundScoreSql = """
			INSERT INTO game_round_player_scores (
			    room_code, game_round_number, player_session_id, round_score, game_points_awarded
			) VALUES (
			    @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
			)
			ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
			SET round_score = EXCLUDED.round_score,
			    game_points_awarded = EXCLUDED.game_points_awarded;
			""";

		foreach (PlayerScoreSnapshotRecord snap in request.AllPlayerScores)
		{
			await connection.ExecuteAsync(
				new CommandDefinition(
					updateTotalSql,
					new { RoomCode = normalizedCode, snap.PlayerSessionId, snap.TotalScore },
					transaction: transaction,
					cancellationToken: cancellationToken));

			if (request.PersistRoundSummaryScores)
			{
				await connection.ExecuteAsync(
					new CommandDefinition(
						upsertRoundScoreSql,
						new
						{
							RoomCode = normalizedCode,
							request.GameRoundNumber,
							snap.PlayerSessionId,
							RoundScore = snap.CurrentRoundScore,
							snap.GamePointsAwarded
						},
						transaction: transaction,
						cancellationToken: cancellationToken));
			}
		}

		await transaction.CommitAsync(cancellationToken);
	}

	public async Task PersistPlayerKickAsync(
		KickPlayerPersistenceRequest request,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(request.RoomCode);

		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

		const string upsertKickSql = """
			INSERT INTO room_kicked_players (
			    room_code, player_session_id, public_player_id, user_id,
			    display_name, kicked_by_user_id, reason
			) VALUES (
			    @RoomCode, @PlayerSessionId, @PublicPlayerId, @UserId,
			    @DisplayName, @KickedByUserId, @Reason
			)
			ON CONFLICT (room_code, player_session_id) DO UPDATE
			SET user_id = COALESCE(room_kicked_players.user_id, EXCLUDED.user_id),
			    reason = EXCLUDED.reason,
			    kicked_at_utc = now();
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				upsertKickSql,
				new
				{
					RoomCode = normalizedCode,
					PlayerSessionId = request.TargetPlayerSessionId,
					PublicPlayerId = request.TargetPublicPlayerId,
					UserId = request.TargetUserId,
					DisplayName = request.TargetDisplayName,
					request.KickedByUserId,
					request.Reason
				},
				transaction: transaction,
				cancellationToken: cancellationToken));

		const string deletePlayerSql = """
			DELETE FROM room_players
			WHERE room_code = @RoomCode
			  AND player_session_id = @PlayerSessionId;

			DELETE FROM game_round_player_scores
			WHERE room_code = @RoomCode
			  AND player_session_id = @PlayerSessionId;
			""";

		await connection.ExecuteAsync(
			new CommandDefinition(
				deletePlayerSql,
				new { RoomCode = normalizedCode, PlayerSessionId = request.TargetPlayerSessionId },
				transaction: transaction,
				cancellationToken: cancellationToken));

		const string updateTotalSql = """
			UPDATE room_players
			SET total_score = @TotalScore
			WHERE room_code = @RoomCode
			  AND player_session_id = @PlayerSessionId;
			""";

		foreach ((string sid, int totalScore) in request.RemainingTotalScores)
		{
			await connection.ExecuteAsync(
				new CommandDefinition(
					updateTotalSql,
					new { RoomCode = normalizedCode, PlayerSessionId = sid, TotalScore = totalScore },
					transaction: transaction,
					cancellationToken: cancellationToken));
		}

		const string upsertRoundScoreSql = """
			INSERT INTO game_round_player_scores (
			    room_code, game_round_number, player_session_id, round_score, game_points_awarded
			) VALUES (
			    @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
			)
			ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
			SET round_score = EXCLUDED.round_score,
			    game_points_awarded = EXCLUDED.game_points_awarded;
			""";

		foreach ((int roundNum, PlayerScoreSnapshotRecord snap) in request.RemainingRoundSnapshots)
		{
			await connection.ExecuteAsync(
				new CommandDefinition(
					upsertRoundScoreSql,
					new
					{
						RoomCode = normalizedCode,
						GameRoundNumber = roundNum,
						snap.PlayerSessionId,
						RoundScore = snap.CurrentRoundScore,
						snap.GamePointsAwarded
					},
					transaction: transaction,
					cancellationToken: cancellationToken));
		}

		await transaction.CommitAsync(cancellationToken);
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
			    WHERE status IN ('Buffering', 'Playing', 'Paused', 'RoundSummary', 'SongSummary', '1', '2', '3', '4', '6')
			      AND (heartbeat_utc < now() - (@StaleAfterMs * interval '1 millisecond')
			           OR (@IncludeOwnedOnStartup = true AND owner_instance_id = @OwnerInstanceId))
			    RETURNING
			        room_code AS RoomCode,
			        host_user_id AS HostUserId,
			        host_name AS HostName,
			        host_token_hash AS HostTokenHash,
			        display_token_hash AS DisplayTokenHash,
			        status AS Status,
			        current_round_number AS CurrentRoundNumber,
			        total_rounds AS TotalRounds,
			        songs_per_round AS SongsPerRound,
			        scoring_mode AS ScoringMode,
			        current_game_round_number AS CurrentGameRoundNumber,
			        current_song_number AS CurrentSongNumber,
			        owner_instance_id AS OwnerInstanceId,
			        heartbeat_utc AS HeartbeatUtc,
			        provider_type AS ProviderType,
			        external_playlist_id AS ExternalPlaylistId,
			        playlist_track_ids AS PlaylistTrackIds,
			        end_song_early_enabled AS EndSongEarlyEnabled,
			        auto_advance_enabled AS AutoAdvanceEnabled,
			        summary_duration_ms AS SummaryDurationMs,
			        scoreboard_reveal_interval_ms AS ScoreboardRevealIntervalMs
			)
			SELECT
			    RoomCode,
			    HostUserId,
			    HostName,
			    HostTokenHash,
			    DisplayTokenHash,
			    Status,
			    CurrentRoundNumber,
			    TotalRounds,
			    SongsPerRound,
			    ScoringMode,
			    CurrentGameRoundNumber,
			    CurrentSongNumber,
			    OwnerInstanceId,
			    HeartbeatUtc,
			    ProviderType,
			    ExternalPlaylistId,
			    PlaylistTrackIds,
			    EndSongEarlyEnabled,
			    AutoAdvanceEnabled,
			    SummaryDurationMs,
			    ScoreboardRevealIntervalMs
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
			    r.game_round_number AS GameRoundNumber,
			    r.song_number AS SongNumber,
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
			    current_round_score AS CurrentRoundScore,
			    current_song_score AS CurrentSongScore,
			    COALESCE(last_song_points, 0) AS LastSongPoints,
			    is_connected AS IsConnected,
			    last_seen_utc AS LastSeenUtc
			FROM room_players
			WHERE room_code = ANY(@RoomCodes)
			ORDER BY total_score DESC, last_seen_utc ASC;
			""";

		List<RecoveredPlayerDbRow> playerRows = (await connection.QueryAsync<RecoveredPlayerDbRow>(
			new CommandDefinition(playersSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
			.ToList();

		const string roundConfigsSql = """
			SELECT
			    room_code AS RoomCode,
			    game_round_number AS GameRoundNumber,
			    provider_type AS ProviderType,
			    external_playlist_id AS ExternalPlaylistId,
			    playlist_name AS PlaylistName,
			    configured_songs_count AS ConfiguredSongsCount,
			    effective_songs_count AS EffectiveSongsCount,
			    is_capped_to_playlist AS IsCappedToPlaylist,
			    playlist_track_ids AS PlaylistTrackIds,
			    queued_track_ids AS QueuedTrackIds
			FROM game_round_configs
			WHERE room_code = ANY(@RoomCodes)
			ORDER BY room_code ASC, game_round_number ASC;
			""";

		List<RecoveredRoundConfigDbRow> roundConfigRows = (await connection.QueryAsync<RecoveredRoundConfigDbRow>(
			new CommandDefinition(roundConfigsSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
			.ToList();

		const string roundPlayerScoresSql = """
			SELECT
			    room_code AS RoomCode,
			    game_round_number AS GameRoundNumber,
			    player_session_id AS PlayerSessionId,
			    round_score AS RoundScore,
			    game_points_awarded AS GamePointsAwarded
			FROM game_round_player_scores
			WHERE room_code = ANY(@RoomCodes)
			ORDER BY game_round_number ASC;
			""";

		List<RecoveredRoundPlayerScoreDbRow> roundPlayerScoreRows = (await connection.QueryAsync<RecoveredRoundPlayerScoreDbRow>(
			new CommandDefinition(roundPlayerScoresSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
			.ToList();

		const string kickedPlayersSql = """
			SELECT
			    room_code AS RoomCode,
			    player_session_id AS PlayerSessionId,
			    public_player_id AS PublicPlayerId,
			    user_id AS UserId
			FROM room_kicked_players
			WHERE room_code = ANY(@RoomCodes);
			""";

		List<RecoveredKickedPlayerDbRow> kickedPlayerRows = (await connection.QueryAsync<RecoveredKickedPlayerDbRow>(
			new CommandDefinition(kickedPlayersSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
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
		ILookup<string, RecoveredRoundConfigDbRow> configsByRoom = roundConfigRows.ToLookup(c => c.RoomCode, StringComparer.Ordinal);
		ILookup<string, RecoveredRoundPlayerScoreDbRow> roundScoresByRoom = roundPlayerScoreRows.ToLookup(s => s.RoomCode, StringComparer.Ordinal);
		ILookup<string, RecoveredKickedPlayerDbRow> kickedByRoom = kickedPlayerRows.ToLookup(k => k.RoomCode, StringComparer.Ordinal);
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
						roundRow.DurationMs),
					roundRow.GameRoundNumber,
					roundRow.SongNumber);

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
					ToUtcOffset(p.LastSeenUtc),
					p.CurrentRoundScore,
					p.CurrentSongScore,
					p.LastSongPoints))
				.ToArray();

			IReadOnlyList<RoomRoundPlanSpec>? roundPlans = configsByRoom[room.RoomCode]
				.Select(c => new RoomRoundPlanSpec(
					c.GameRoundNumber,
					string.IsNullOrWhiteSpace(c.ProviderType) ? "local" : c.ProviderType.Trim().ToLowerInvariant(),
					c.ExternalPlaylistId,
					c.PlaylistName,
					c.ConfiguredSongsCount,
					c.EffectiveSongsCount,
					c.IsCappedToPlaylist,
					c.PlaylistTrackIds is { Length: > 0 } ? c.PlaylistTrackIds : null,
					c.QueuedTrackIds is { Length: > 0 } ? c.QueuedTrackIds : null))
				.ToArray();

			IReadOnlyList<RecoveredRoundPlayerScore>? roundPlayerScores = roundScoresByRoom[room.RoomCode]
				.Select(s => new RecoveredRoundPlayerScore(
					s.GameRoundNumber,
					s.PlayerSessionId,
					s.RoundScore,
					s.GamePointsAwarded))
				.ToArray();

			ScoringMode parsedScoringMode = Enum.TryParse(room.ScoringMode, ignoreCase: true, out ScoringMode sm)
				? sm
				: ScoringMode.Absolute;

			IReadOnlyList<RecoveredKickedPlayer>? kickedPlayers = kickedByRoom[room.RoomCode]
				.Select(k => new RecoveredKickedPlayer(k.PlayerSessionId, k.PublicPlayerId, k.UserId))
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
				room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null,
				Math.Max(1, room.SongsPerRound),
				parsedScoringMode,
				room.CurrentGameRoundNumber,
				room.CurrentSongNumber,
				roundPlans is { Count: > 0 } ? roundPlans : null,
				roundPlayerScores is { Count: > 0 } ? roundPlayerScores : null,
				room.DisplayTokenHash,
				kickedPlayers is { Count: > 0 } ? kickedPlayers : null,
				room.EndSongEarlyEnabled,
				room.AutoAdvanceEnabled,
				RoomRuntimeState.ClampSummaryDurationMs(room.SummaryDurationMs),
				ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(room.ScoreboardRevealIntervalMs)
					? room.ScoreboardRevealIntervalMs
					: ScoreCalculator.DefaultRevealStepIntervalMs));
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
		public string? DisplayTokenHash { get; set; }
		public required int TotalRounds { get; init; }
		public string OwnerInstanceId { get; set; } = string.Empty;
		public string ProviderType { get; init; } = "local";
		public string? ExternalPlaylistId { get; init; }
		public IReadOnlyList<SelectedTrack>? PlaylistTracks { get; init; }
		public int SongsPerRound { get; init; } = 1;
		public ScoringMode ScoringMode { get; init; } = ScoringMode.Absolute;
		public Dictionary<int, RoomRoundPlanSpec> RoundPlans { get; } = [];
		public RoomStatus Status { get; set; } = RoomStatus.Lobby;
		public int CurrentRoundNumber { get; set; }
		public int CurrentGameRoundNumber { get; set; }
		public int CurrentSongNumber { get; set; }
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
		IReadOnlyList<SelectedTrack>? playlistTracks = null,
		int songsPerRound = 1,
		ScoringMode scoringMode = ScoringMode.Absolute,
		IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null)
	{
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
			? "local"
			: providerType.Trim().ToLowerInvariant();
		RoomStateEntry entry = new()
		{
			RoomCode = normalizedCode,
			HostUserId = hostUserId,
			HostTokenHash = hostTokenHash,
			TotalRounds = totalRounds,
			OwnerInstanceId = ownerInstanceId,
			ProviderType = normalizedProvider,
			ExternalPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId) ? null : externalPlaylistId.Trim(),
			PlaylistTracks = playlistTracks is { Count: > 0 } ? [.. playlistTracks] : null,
			SongsPerRound = Math.Max(1, songsPerRound),
			ScoringMode = scoringMode
		};

		if (roundPlans is { Count: > 0 })
		{
			foreach (RoomRoundPlanSpec plan in roundPlans)
			{
				entry.RoundPlans[plan.GameRoundNumber] = plan;
			}
		}

		_rooms[normalizedCode] = entry;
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
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundAsync(
		string roomCode,
		Guid hostUserId,
		string hostToken,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken, verifyHostToken: true, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		string maskedInitial,
		string providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, requestedGameRoundNumber: 0, requestedSongNumber: 0, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId: null, cancellationToken);

	public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
		string roomCode,
		Guid hostUserId,
		int roundNumber,
		int gameRoundNumber,
		int songNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken = default) =>
		StartRoundCoreAsync(roomCode, hostUserId, hostToken: null, verifyHostToken: false, roundNumber, gameRoundNumber, songNumber, maskedInitial, providerType, allowedTrackIds, preferredTrackId, cancellationToken);

	public Task UpdateRoundPlanConfigAsync(
		string roomCode,
		RoomRoundPlanSpec updatedPlan,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(updatedPlan);
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.RoundPlans[updatedPlan.GameRoundNumber] = updatedPlan;
			}
		}

		return Task.CompletedTask;
	}

	public Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
		IReadOnlyCollection<Guid> trackIds,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		if (trackIds is null || trackIds.Count == 0)
		{
			return Task.FromResult<IReadOnlyList<SelectedTrack>>([]);
		}

		HashSet<Guid> wanted = [.. trackIds];
		List<SelectedTrack> found = [];
		lock (_tracksLock)
		{
			foreach (CatalogTrackRecord t in _tracks)
			{
				if (wanted.Contains(t.TrackId))
				{
					found.Add(new SelectedTrack(
						t.TrackId,
						t.RawTitle,
						t.CleanTitle,
						t.ArtistName,
						t.AlbumArtUrl,
						t.ProviderType,
						!string.IsNullOrWhiteSpace(t.AudioUrl) ? t.AudioUrl : t.ExternalTrackId ?? string.Empty,
						t.StartOffsetMs,
						t.DurationMs));
				}
			}
		}

		return Task.FromResult<IReadOnlyList<SelectedTrack>>(found);
	}

	private Task<StartedRoundRecord> StartRoundCoreAsync(
		string roomCode,
		Guid hostUserId,
		string? hostToken,
		bool verifyHostToken,
		int roundNumber,
		int requestedGameRoundNumber,
		int requestedSongNumber,
		string maskedInitial,
		string? providerType,
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

		RoomStateEntry room = _rooms.GetOrAdd(normalizedCode, code => new RoomStateEntry
		{
			RoomCode = code,
			HostUserId = hostUserId,
			HostTokenHash = string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
			TotalRounds = 20,
			SongsPerRound = 50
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

			int songsPerRound = Math.Max(1, room.SongsPerRound);
			int gameRoundNumber = requestedGameRoundNumber > 0
				? requestedGameRoundNumber
				: (songsPerRound <= 1 ? roundNumber : ((Math.Max(1, roundNumber) - 1) / songsPerRound) + 1);
			int songNumber = requestedSongNumber > 0
				? requestedSongNumber
				: (songsPerRound <= 1 ? 1 : ((Math.Max(1, roundNumber) - 1) % songsPerRound) + 1);

			if (gameRoundNumber < 1 || gameRoundNumber > room.TotalRounds)
			{
				throw new InvalidOperationException($"Game round number {gameRoundNumber} is outside room total rounds (1..{room.TotalRounds}).");
			}

			room.RoundPlans.TryGetValue(gameRoundNumber, out RoomRoundPlanSpec? plan);
			int effectiveSongsInRound = Math.Max(1, plan?.EffectiveSongsCount ?? songsPerRound);
			if (songNumber < 1 || songNumber > effectiveSongsInRound)
			{
				throw new InvalidOperationException($"Song number {songNumber} is outside round {gameRoundNumber} songs (1..{effectiveSongsInRound}).");
			}

			string? effectiveProvider = !string.IsNullOrWhiteSpace(providerType)
				? providerType
				: plan?.ProviderType;
			IReadOnlyCollection<Guid>? effectiveAllowed = allowedTrackIds is { Count: > 0 }
				? allowedTrackIds
				: plan?.PlaylistTrackIds;

			Guid? resolvedPreferredId = preferredTrackId;
			if (!resolvedPreferredId.HasValue &&
			    plan?.QueuedTrackIds is { Count: > 0 } queuedIds &&
			    songNumber - 1 >= 0 &&
			    songNumber - 1 < queuedIds.Count)
			{
				resolvedPreferredId = queuedIds[songNumber - 1];
			}

			SelectedTrack track = SelectTrackCore(room, effectiveProvider, effectiveAllowed, resolvedPreferredId);
			room.UsedTrackIds.Add(track.TrackId);
			room.CurrentRoundNumber = roundNumber;
			room.CurrentGameRoundNumber = gameRoundNumber;
			room.CurrentSongNumber = songNumber;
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
				track,
				gameRoundNumber,
				songNumber,
				effectiveSongsInRound));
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
		CancellationToken cancellationToken = default) =>
		CompleteRoundAsync(
			roomCode,
			roundId,
			endedAtUtc,
			new CompleteRoundPersistenceOptions(RoomStatus.RoundSummary, 0, 0, PersistRoundSummaryScores: false),
			cancellationToken);

	public Task CompleteRoundAsync(
		string roomCode,
		Guid roundId,
		DateTimeOffset endedAtUtc,
		CompleteRoundPersistenceOptions options,
		CancellationToken cancellationToken = default)
	{
		_ = roundId;
		_ = endedAtUtc;
		cancellationToken.ThrowIfCancellationRequested();
		UpdateStatus(roomCode, options.NextRoomStatus);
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

	public Task UpdateDisplayTokenHashAsync(
		string roomCode,
		string displayTokenHash,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
		if (_rooms.TryGetValue(normalizedCode, out RoomStateEntry? room))
		{
			lock (room)
			{
				room.DisplayTokenHash = displayTokenHash;
			}
		}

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
		IReadOnlyCollection<Guid>? allowedTrackIds,
		Guid? preferredTrackId = null)
	{
		if (preferredTrackId.HasValue)
		{
			if (room?.PlaylistTracks is { Count: > 0 } roomPlaylist)
			{
				SelectedTrack? playlistMatch = roomPlaylist.FirstOrDefault(t => t.TrackId == preferredTrackId.Value);
				if (playlistMatch is not null)
				{
					return playlistMatch;
				}
			}

			lock (_tracksLock)
			{
				CatalogTrackRecord? catalogMatch = _tracks.FirstOrDefault(t => t.IsActive && t.TrackId == preferredTrackId.Value);
				if (catalogMatch is not null)
				{
					return new SelectedTrack(
						catalogMatch.TrackId,
						catalogMatch.RawTitle,
						catalogMatch.CleanTitle,
						catalogMatch.ArtistName,
						catalogMatch.AlbumArtUrl,
						catalogMatch.ProviderType,
						!string.IsNullOrWhiteSpace(catalogMatch.AudioUrl) ? catalogMatch.AudioUrl : catalogMatch.ExternalTrackId ?? string.Empty,
						catalogMatch.StartOffsetMs,
						catalogMatch.DurationMs);
				}
			}
		}
		string effectiveProvider = !string.IsNullOrWhiteSpace(providerTypeOverride)
			? providerTypeOverride.Trim().ToLowerInvariant()
			: (!string.IsNullOrWhiteSpace(room?.ProviderType) ? room.ProviderType.Trim().ToLowerInvariant() : "local");

		HashSet<Guid>? allowedSet = allowedTrackIds is { Count: > 0 }
			? [.. allowedTrackIds]
			: null;

		if (room?.PlaylistTracks is { Count: > 0 } playlistTracks)
		{
			List<SelectedTrack> matchingPlaylist = playlistTracks
				.Where(t =>
					string.Equals(t.ProviderType, effectiveProvider, StringComparison.OrdinalIgnoreCase) &&
					(allowedSet is null || allowedSet.Contains(t.TrackId)))
				.ToList();
			if (matchingPlaylist.Count > 0)
			{
				List<SelectedTrack> unusedPlaylist = matchingPlaylist
					.Where(t => !room.UsedTrackIds.Contains(t.TrackId))
					.ToList();
				if (unusedPlaylist.Count > 0)
				{
					return unusedPlaylist[RandomNumberGenerator.GetInt32(unusedPlaylist.Count)];
				}

				return matchingPlaylist[RandomNumberGenerator.GetInt32(matchingPlaylist.Count)];
			}
		}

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
