using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Persistence.RoomState;
using Npgsql;

namespace Musically.API.Persistence.Projectors;

/// <summary>
/// Background service that batches causal <see cref="RoomEventEnvelope"/> writes, round-boundary
/// <see cref="RoomRuntimeSnapshot"/> upserts, and reactive relational SQL projections via a bounded channel.
/// </summary>
public sealed class RoomEventPersistenceHostedService : BackgroundService, IRoomEventSink
{
    public const int DefaultBatchSize = 200;
    public const int DefaultChannelCapacity = 20_000;
    public static readonly TimeSpan DefaultFlushInterval = TimeSpan.FromMilliseconds(25);

    private sealed record PendingWorkItem(
        PersistedRoomEventRecord? EventRecord = null,
        PersistedRoomSnapshotRecord? SnapshotRecord = null,
        ProjectedRoomEventItem? ProjectionItem = null);

    private readonly IRoomEventStore? _eventStore;
    private readonly IRoomEventRelationalProjector? _relationalProjector;
    private readonly ILogger<RoomEventPersistenceHostedService> _logger;
    private readonly TimeSpan _flushInterval;
    private readonly int _batchSize;
    private readonly Channel<PendingWorkItem> _channel;
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private readonly Lock _batchWaitLock = new();
    private CancellationTokenSource? _batchWaitCts;
    private int _disposed;

    [ActivatorUtilitiesConstructor]
    public RoomEventPersistenceHostedService(
        IRoomEventStore? eventStore = null,
        IRoomEventRelationalProjector? relationalProjector = null,
        ILogger<RoomEventPersistenceHostedService>? logger = null)
        : this(eventStore, relationalProjector, logger, DefaultFlushInterval, DefaultBatchSize, DefaultChannelCapacity)
    {
    }

    public RoomEventPersistenceHostedService(
        IRoomEventStore? eventStore,
        ILogger<RoomEventPersistenceHostedService>? logger,
        TimeSpan flushInterval,
        int batchSize,
        int capacity = DefaultChannelCapacity)
        : this(eventStore, relationalProjector: null, logger, flushInterval, batchSize, capacity)
    {
    }

    public RoomEventPersistenceHostedService(
        IRoomEventStore? eventStore,
        IRoomEventRelationalProjector? relationalProjector,
        ILogger<RoomEventPersistenceHostedService>? logger,
        TimeSpan flushInterval,
        int batchSize,
        int capacity = DefaultChannelCapacity)
    {
        if (flushInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(flushInterval), "Flush interval must be positive.");
        }

        if (batchSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be positive.");
        }

        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Channel capacity must be positive.");
        }

        _eventStore = eventStore;
        _relationalProjector = relationalProjector;
        _logger = logger ?? NullLogger<RoomEventPersistenceHostedService>.Instance;
        _flushInterval = flushInterval;
        _batchSize = batchSize;
        _channel = Channel.CreateBounded<PendingWorkItem>(new BoundedChannelOptions(capacity)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    public bool TryEnqueueEvent(RoomEventEnvelope envelope, RoomRelationalProjection? projection = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (_eventStore is null || Volatile.Read(ref _disposed) != 0)
        {
            return true;
        }

        (string eventType, string payloadJson) = RoomEventSerializer.SerializePayload(envelope.Payload);
        PersistedRoomEventRecord record = new(
            envelope.RoomCode,
            envelope.Seq,
            eventType,
            envelope.SchemaVersion,
            payloadJson,
            envelope.OccurredAtUtc);

        ProjectedRoomEventItem? projItem = _relationalProjector is not null
            ? new ProjectedRoomEventItem(envelope, projection)
            : null;

        return TryWriteItem(new PendingWorkItem(EventRecord: record, ProjectionItem: projItem), envelope.RoomCode, envelope.Seq);
    }

    public bool TryEnqueueSnapshot(RoomRuntimeSnapshot snapshot, long seq, DateTimeOffset updatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (_eventStore is null || Volatile.Read(ref _disposed) != 0)
        {
            return true;
        }

        string snapshotJson = RoomSnapshotMapper.Serialize(snapshot);
        PersistedRoomSnapshotRecord record = new(
            snapshot.RoomCode,
            seq,
            RoomRuntimeSnapshot.CurrentSchemaVersion,
            snapshotJson,
            updatedAtUtc);

        return TryWriteItem(new PendingWorkItem(SnapshotRecord: record), snapshot.RoomCode, seq);
    }

    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        if (_eventStore is null || Volatile.Read(ref _disposed) != 0)
        {
            return Task.CompletedTask;
        }

        return DrainInternalAsync(cancellationToken);
    }

    private async Task DrainInternalAsync(CancellationToken cancellationToken)
    {
        SignalBatchWait();
        await _flushLock.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                List<PendingWorkItem> batch = ReadBatch();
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
        if (_eventStore is null)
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
                    List<PendingWorkItem> batch = ReadBatch();
                    if (batch.Count > 0)
                    {
                        await FlushBatchAsync(batch, CancellationToken.None);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Failed to persist room event batch to backing store.");
                }
                finally
                {
                    _flushLock.Release();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown; remaining buffered items flush in StopAsync.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.Writer.TryComplete();
        SignalBatchWait();
        await base.StopAsync(cancellationToken);
        if (Volatile.Read(ref _disposed) == 0)
        {
            await DrainAsync(cancellationToken);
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

    private bool TryWriteItem(PendingWorkItem item, string roomCode, long seq)
    {
        bool written = _channel.Writer.TryWrite(item);
        if (!written)
        {
            _logger.LogWarning(
                "Room event persistence channel saturated; dropped item for room {RoomCode} at seq {Seq}.",
                roomCode,
                seq);
            return false;
        }

        if (_channel.Reader.Count >= _batchSize)
        {
            SignalBatchWait();
        }

        return true;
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
            // Woken early by batch size threshold or DrainAsync/StopAsync.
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

    private List<PendingWorkItem> ReadBatch()
    {
        List<PendingWorkItem> batch = new(Math.Min(_batchSize, Math.Max(1, _channel.Reader.Count)));
        while (batch.Count < _batchSize && _channel.Reader.TryRead(out PendingWorkItem? item))
        {
            batch.Add(item);
        }

        return batch;
    }

    private async Task FlushBatchAsync(IReadOnlyList<PendingWorkItem> batch, CancellationToken cancellationToken)
    {
        if (_eventStore is null || batch.Count == 0)
        {
            return;
        }

        List<PersistedRoomEventRecord> events = [];
        List<ProjectedRoomEventItem> projectionItems = [];
        Dictionary<string, PersistedRoomSnapshotRecord> latestSnapshots = new(StringComparer.Ordinal);

        for (int i = 0; i < batch.Count; i++)
        {
            PendingWorkItem item = batch[i];
            if (item.EventRecord is not null)
            {
                events.Add(item.EventRecord);
            }

            if (item.ProjectionItem is not null)
            {
                projectionItems.Add(item.ProjectionItem);
            }

            if (item.SnapshotRecord is { } snap &&
                (!latestSnapshots.TryGetValue(snap.RoomCode, out PersistedRoomSnapshotRecord? existing) ||
                 snap.Seq >= existing.Seq))
            {
                latestSnapshots[snap.RoomCode] = snap;
            }
        }

        if (events.Count > 0)
        {
            try
            {
                await _eventStore.AppendEventsAsync(events, cancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                foreach (IGrouping<string, PersistedRoomEventRecord> group in events.GroupBy(e => e.RoomCode, StringComparer.Ordinal))
                {
                    try
                    {
                        await _eventStore.AppendEventsAsync([.. group], cancellationToken);
                    }
                    catch (PostgresException innerEx) when (innerEx.SqlState == PostgresErrorCodes.ForeignKeyViolation)
                    {
                        _logger.LogDebug(innerEx, "Skipping room_events flush for missing/deleted room {RoomCode}.", group.Key);
                    }
                }
            }
        }

        if (_relationalProjector is not null && projectionItems.Count > 0)
        {
            await _relationalProjector.ProjectEventsAsync(projectionItems, cancellationToken);
        }

        foreach (PersistedRoomSnapshotRecord snapshot in latestSnapshots.Values)
        {
            try
            {
                await _eventStore.UpsertSnapshotAsync(snapshot, cancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                _logger.LogDebug(ex, "Skipping room_snapshots flush for missing/deleted room {RoomCode}.", snapshot.RoomCode);
            }
        }
    }
}
