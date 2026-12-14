using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game.Engine;
using Npgsql;
using NpgsqlTypes;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Non-blocking sink for round solve events produced on the SignalR hot path.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Async solve persistence sink contract")]
public interface ISolveEventSink
{
	bool TryEnqueue(RoundSolveEvent evt);

	ValueTask EnqueueAsync(RoundSolveEvent evt, CancellationToken cancellationToken = default);

	Task DrainAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// [Layer 0] No-op solve event sink used in unit tests or environments without PostgreSQL.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class NoOpSolveEventSink : ISolveEventSink
{
	public bool TryEnqueue(RoundSolveEvent evt)
	{
		_ = evt;
		return true;
	}

	public ValueTask EnqueueAsync(RoundSolveEvent evt, CancellationToken cancellationToken = default)
	{
		_ = evt;
		_ = cancellationToken;
		return ValueTask.CompletedTask;
	}

	public Task DrainAsync(CancellationToken cancellationToken = default)
	{
		_ = cancellationToken;
		return Task.CompletedTask;
	}
}

/// <summary>
/// [Layer 0] Background service that batches <see cref="RoundSolveEvent"/> items every 500ms or 50 items
/// and persists them inside a single idempotent PostgreSQL transaction.
/// Gracefully acts as a no-op sink when <see cref="NpgsqlDataSource"/> is null.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Batched Channel PostgreSQL solve persistence sink")]
public sealed class RoundPersistenceHostedService : BackgroundService, ISolveEventSink
{
	public const int DefaultBatchSize = 50;
	public static readonly TimeSpan DefaultFlushInterval = TimeSpan.FromMilliseconds(500);

	private sealed record AggregatedPlayerScore(
		string RoomCode,
		string PlayerSessionId,
		Guid? UserId,
		string DisplayName,
		int MaxTotalScore);

	private readonly NpgsqlDataSource? _dataSource;
	private readonly ILogger<RoundPersistenceHostedService> _logger;
	private readonly TimeSpan _flushInterval;
	private readonly int _batchSize;
	private readonly Channel<RoundSolveEvent> _channel;
	private readonly SemaphoreSlim _flushLock = new(1, 1);
	private readonly Lock _batchWaitLock = new();
	private CancellationTokenSource? _batchWaitCts;
	private int _disposed;

	[ActivatorUtilitiesConstructor]
	public RoundPersistenceHostedService(
		NpgsqlDataSource? dataSource = null,
		ILogger<RoundPersistenceHostedService>? logger = null)
		: this(dataSource, logger, DefaultFlushInterval, DefaultBatchSize)
	{
	}

	public RoundPersistenceHostedService(
		NpgsqlDataSource? dataSource,
		ILogger<RoundPersistenceHostedService>? logger,
		TimeSpan flushInterval,
		int batchSize)
	{
		if (flushInterval <= TimeSpan.Zero)
		{
			throw new ArgumentOutOfRangeException(nameof(flushInterval), "Flush interval must be positive.");
		}

		if (batchSize <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be positive.");
		}

		_dataSource = dataSource;
		_logger = logger ?? NullLogger<RoundPersistenceHostedService>.Instance;
		_flushInterval = flushInterval;
		_batchSize = batchSize;
		_channel = Channel.CreateUnbounded<RoundSolveEvent>(new UnboundedChannelOptions
		{
			SingleReader = false,
			SingleWriter = false
		});
	}

	public bool TryEnqueue(RoundSolveEvent evt)
	{
		ArgumentNullException.ThrowIfNull(evt);
		if (_dataSource is null)
		{
			return true;
		}

		bool written = _channel.Writer.TryWrite(evt.Normalized());
		if (written && _channel.Reader.Count >= _batchSize)
		{
			SignalBatchWait();
		}

		return written;
	}

	public async ValueTask EnqueueAsync(RoundSolveEvent evt, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(evt);
		if (_dataSource is null)
		{
			return;
		}

		cancellationToken.ThrowIfCancellationRequested();
		await _channel.Writer.WriteAsync(evt.Normalized(), cancellationToken);
		if (_channel.Reader.Count >= _batchSize)
		{
			SignalBatchWait();
		}
	}

	public Task DrainAsync(CancellationToken cancellationToken = default) =>
		DrainPendingAsync(cancellationToken);

	public async Task DrainPendingAsync(CancellationToken cancellationToken = default)
	{
		if (_dataSource is null || Volatile.Read(ref _disposed) != 0)
		{
			return;
		}

		SignalBatchWait();
		await _flushLock.WaitAsync(cancellationToken);
		try
		{
			while (true)
			{
				List<RoundSolveEvent> batch = ReadBatch();
				if (batch.Count == 0)
				{
					break;
				}

				await FlushBatchAsync(batch, cancellationToken);
			}
		}
		finally
		{
			_flushLock.Release();
		}
	}

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (_dataSource is null)
		{
			return;
		}

		try
		{
			while (!stoppingToken.IsCancellationRequested)
			{
				bool hasData = await _channel.Reader.WaitToReadAsync(stoppingToken);
				if (!hasData)
				{
					break;
				}

				await WaitForBatchWindowOrThresholdAsync(stoppingToken);

				await _flushLock.WaitAsync(CancellationToken.None);
				try
				{
					List<RoundSolveEvent> batch = ReadBatch();
					if (batch.Count > 0)
					{
						await FlushBatchAsync(batch, CancellationToken.None);
					}
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					_logger.LogError(ex, "Failed to persist round solve batch to PostgreSQL.");
				}
				finally
				{
					_flushLock.Release();
				}
			}
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
			// Graceful shutdown; remaining buffered events are drained in StopAsync.
		}
	}

	public override async Task StopAsync(CancellationToken cancellationToken)
	{
		_channel.Writer.TryComplete();
		SignalBatchWait();
		await base.StopAsync(cancellationToken);
		if (Volatile.Read(ref _disposed) == 0)
		{
			await DrainPendingAsync(cancellationToken);
		}
	}

	public override void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		_flushLock.Dispose();
		lock (_batchWaitLock)
		{
			_batchWaitCts?.Dispose();
			_batchWaitCts = null;
		}

		base.Dispose();
	}

	private async Task WaitForBatchWindowOrThresholdAsync(CancellationToken stoppingToken)
	{
		CancellationTokenSource? waitCts = null;
		lock (_batchWaitLock)
		{
			if (_channel.Reader.Count >= _batchSize)
			{
				return;
			}

			waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
			_batchWaitCts = waitCts;
		}

		try
		{
			await Task.Delay(_flushInterval, waitCts.Token);
		}
		catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
		{
			// Woken early because batch threshold was reached or drain/shutdown began.
		}
		finally
		{
			lock (_batchWaitLock)
			{
				if (ReferenceEquals(_batchWaitCts, waitCts))
				{
					_batchWaitCts = null;
				}
			}

			waitCts.Dispose();
		}
	}

	private void SignalBatchWait()
	{
		lock (_batchWaitLock)
		{
			_batchWaitCts?.Cancel();
		}
	}

	private List<RoundSolveEvent> ReadBatch()
	{
		List<RoundSolveEvent> batch = new(Math.Min(_batchSize, Math.Max(1, _channel.Reader.Count)));
		while (batch.Count < _batchSize && _channel.Reader.TryRead(out RoundSolveEvent? evt))
		{
			batch.Add(evt);
		}

		return batch;
	}

	private async Task FlushBatchAsync(IReadOnlyList<RoundSolveEvent> batch, CancellationToken cancellationToken)
	{
		if (_dataSource is null || batch.Count == 0)
		{
			return;
		}

		Dictionary<(string RoomCode, string PlayerSessionId), AggregatedPlayerScore> playerUpdates = [];
		foreach (RoundSolveEvent evt in batch)
		{
			(string RoomCode, string PlayerSessionId) key = (evt.RoomCode, evt.PlayerSessionId);
			if (playerUpdates.TryGetValue(key, out AggregatedPlayerScore? existing))
			{
				playerUpdates[key] = new AggregatedPlayerScore(
					evt.RoomCode,
					evt.PlayerSessionId,
					evt.UserId ?? existing.UserId,
					string.IsNullOrWhiteSpace(evt.DisplayName) ? existing.DisplayName : evt.DisplayName,
					Math.Max(existing.MaxTotalScore, evt.AuthoritativeTotalScore));
			}
			else
			{
				playerUpdates[key] = new AggregatedPlayerScore(
					evt.RoomCode,
					evt.PlayerSessionId,
					evt.UserId,
					string.IsNullOrWhiteSpace(evt.DisplayName) ? "Player" : evt.DisplayName,
					evt.AuthoritativeTotalScore);
			}
		}

		const string upsertPlayerSql = """
			INSERT INTO room_players (
			    room_code,
			    player_session_id,
			    user_id,
			    display_name,
			    total_score,
			    is_connected,
			    last_seen_utc
			)
			VALUES (
			    @RoomCode,
			    @PlayerSessionId,
			    @UserId,
			    @DisplayName,
			    @AuthoritativeTotalScore,
			    true,
			    now()
			)
			ON CONFLICT (room_code, player_session_id) DO UPDATE
			SET total_score = GREATEST(room_players.total_score, EXCLUDED.total_score),
			    user_id = COALESCE(room_players.user_id, EXCLUDED.user_id),
			    last_seen_utc = now();
			""";

		const string insertRoundResultSql = """
			INSERT INTO round_results (
			    round_id,
			    room_code,
			    round_number,
			    track_id,
			    player_session_id,
			    solve_target,
			    user_id,
			    points_awarded,
			    solve_time_ms,
			    created_at_utc
			)
			SELECT
			    @RoundId,
			    @RoomCode,
			    @RoundNumber,
			    r.track_id,
			    @PlayerSessionId,
			    @SolveTarget,
			    COALESCE(
			        @UserId,
			        (SELECT rp.user_id
			         FROM room_players rp
			         WHERE rp.room_code = @RoomCode
			           AND rp.player_session_id = @PlayerSessionId)
			    ),
			    @PointsAwarded,
			    @SolveTimeMs,
			    @SolvedAtUtc
			FROM rounds r
			WHERE r.round_id = @RoundId
			ON CONFLICT (round_id, player_session_id, solve_target) DO NOTHING;
			""";

		await using NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
		await using NpgsqlBatch dbBatch = new(connection, transaction);

		foreach (AggregatedPlayerScore player in playerUpdates.Values)
		{
			NpgsqlBatchCommand playerCmd = new(upsertPlayerSql);
			playerCmd.Parameters.AddWithValue("RoomCode", NpgsqlDbType.Varchar, player.RoomCode);
			playerCmd.Parameters.AddWithValue("PlayerSessionId", NpgsqlDbType.Text, player.PlayerSessionId);
			playerCmd.Parameters.AddWithValue("UserId", NpgsqlDbType.Uuid, (object?)player.UserId ?? DBNull.Value);
			playerCmd.Parameters.AddWithValue("DisplayName", NpgsqlDbType.Text, NormalizeDisplayName(player.DisplayName));
			playerCmd.Parameters.AddWithValue("AuthoritativeTotalScore", NpgsqlDbType.Integer, player.MaxTotalScore);
			dbBatch.BatchCommands.Add(playerCmd);
		}

		foreach (RoundSolveEvent evt in batch)
		{
			NpgsqlBatchCommand resultCmd = new(insertRoundResultSql);
			resultCmd.Parameters.AddWithValue("RoundId", NpgsqlDbType.Uuid, evt.RoundId);
			resultCmd.Parameters.AddWithValue("RoomCode", NpgsqlDbType.Varchar, evt.RoomCode);
			resultCmd.Parameters.AddWithValue("RoundNumber", NpgsqlDbType.Integer, evt.RoundNumber);
			resultCmd.Parameters.AddWithValue("PlayerSessionId", NpgsqlDbType.Text, evt.PlayerSessionId);
			resultCmd.Parameters.AddWithValue("SolveTarget", NpgsqlDbType.Text, evt.SolveTarget);
			resultCmd.Parameters.AddWithValue("UserId", NpgsqlDbType.Uuid, (object?)evt.UserId ?? DBNull.Value);
			resultCmd.Parameters.AddWithValue("PointsAwarded", NpgsqlDbType.Integer, evt.PointsAwarded);
			resultCmd.Parameters.AddWithValue("SolveTimeMs", NpgsqlDbType.Integer, evt.SolveTimeMs);
			resultCmd.Parameters.AddWithValue("SolvedAtUtc", NpgsqlDbType.TimestampTz, evt.SolvedAtUtc.ToUniversalTime());
			dbBatch.BatchCommands.Add(resultCmd);
		}

		await dbBatch.ExecuteNonQueryAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);
	}

	private static string NormalizeDisplayName(string value)
	{
		string trimmed = value.Trim();
		return trimmed.Length <= 40 ? trimmed : trimmed[..40];
	}
}
