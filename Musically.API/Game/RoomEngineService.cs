using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Security;

namespace Musically.API.Game;

/// <summary>
/// Authoritative in-memory game engine coordinating room lifecycle, per-room <see cref="SemaphoreSlim"/> concurrency,
/// 250ms reveal ticks, host drift/pause/resume sync, non-blocking guess evaluation, and crash recovery.
/// </summary>
public sealed class RoomEngineService : IDisposable
{
    private const int RevealBatchChunkSize = 20;
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);

    private sealed record ConnectionBinding(string RoomCode, bool IsHost, string? PlayerSessionId);

    private readonly IRoomDirectoryService _roomDirectory;
    private readonly IRoomStateStore _stateStore;
    private readonly ISolveEventSink _solveEventSink;
    private readonly IHubContext<GameHub, IGameClient> _hubContext;
    private readonly ILogger<RoomEngineService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly string _ownerInstanceId;
    private readonly IMusicProviderRegistry? _providerRegistry;

    private readonly ConcurrentDictionary<string, RoomRuntimeState> _rooms = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConnectionBinding> _connections = new(StringComparer.Ordinal);
    private int _hasCompletedStartupRecovery;

    [ActivatorUtilitiesConstructor]
    public RoomEngineService(
        IRoomDirectoryService roomDirectory,
        IRoomStateStore stateStore,
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        ILogger<RoomEngineService>? logger = null,
        TimeProvider? timeProvider = null,
        IMusicProviderRegistry? providerRegistry = null)
        : this(
            roomDirectory,
            stateStore,
            solveEventSink,
            hubContext,
            logger,
            timeProvider,
            ResolveOwnerInstanceId(),
            providerRegistry)
    {
    }

    public RoomEngineService(
        IRoomDirectoryService roomDirectory,
        IRoomStateStore stateStore,
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        ILogger<RoomEngineService>? logger,
        TimeProvider? timeProvider,
        string ownerInstanceId,
        IMusicProviderRegistry? providerRegistry = null)
    {
        _roomDirectory = roomDirectory;
        _stateStore = stateStore;
        _solveEventSink = solveEventSink;
        _hubContext = hubContext;
        _logger = logger ?? NullLogger<RoomEngineService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ownerInstanceId = string.IsNullOrWhiteSpace(ownerInstanceId)
            ? ResolveOwnerInstanceId()
            : ownerInstanceId.Trim();
        _providerRegistry = providerRegistry;
    }

    public string OwnerInstanceId => _ownerInstanceId;

    public static string ResolveOwnerInstanceId() =>
        Environment.GetEnvironmentVariable("RAILWAY_REPLICA_ID") is { Length: > 0 } replicaId
            ? replicaId
            : Environment.MachineName;

    public bool TryGetRoom(string roomCode, out RoomRuntimeState? state)
    {
        string normalized = GameGroupNames.NormalizeRoomCode(roomCode);
        return _rooms.TryGetValue(normalized, out state);
    }

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance = false,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        string providerType = "local",
        string? externalPlaylistId = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = _providerRegistry?.NormalizeProviderType(providerType)
            ?? (string.IsNullOrWhiteSpace(providerType) ? "local" : providerType.Trim().ToLowerInvariant());
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();

        IReadOnlyList<SelectedTrack>? resolvedSelectedTracks = null;
        IReadOnlyList<Guid>? playlistTrackIds = null;

        if (_providerRegistry is not null)
        {
            IMusicProvider provider = _providerRegistry.GetRequiredProvider(normalizedProvider);
            ResolvePlaylistOutcome playlistOutcome = await provider.ResolvePlaylistTracksAsync(
                hostUserId,
                normalizedPlaylistId,
                cancellationToken);

            IReadOnlyList<ResolvedMusicTrack> resolvedList = playlistOutcome switch
            {
                PlaylistResolutionSuccess success => success.Tracks,
                PlaylistProviderNotConfigured notConfigured => throw new InvalidOperationException(notConfigured.Message),
                PlaylistUserConnectionRequired connectionRequired => throw new InvalidOperationException(connectionRequired.Message),
                PlaylistNotFoundOrInvalid notFound => throw new InvalidOperationException(notFound.Message),
                PlaylistProviderError providerError => throw new InvalidOperationException(providerError.Message)
            };

            if (resolvedList.Count == 0)
            {
                throw new InvalidOperationException("No tracks were resolved for the selected music source.");
            }

            resolvedSelectedTracks = resolvedList.Select(t => t.ToSelectedTrack()).ToArray();
            playlistTrackIds = resolvedList.Select(t => t.TrackId).ToArray();
        }

        CreateRoomResultDto result = await _roomDirectory.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            _ownerInstanceId,
            normalizedProvider,
            normalizedPlaylistId,
            playlistTrackIds,
            cancellationToken);

        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        string sanitizedHostName = PostgresRoomDirectoryService.NormalizeDisplayName(hostName, "Host");
        string hostTokenHash = SecurityGuards.HashHostToken(result.HostToken);

        if (_stateStore is InMemoryRoomStateStore inMemoryStore)
        {
            inMemoryStore.RegisterRoom(
                result.RoomCode,
                hostUserId,
                hostTokenHash,
                clampedRounds,
                _ownerInstanceId,
                normalizedProvider,
                normalizedPlaylistId,
                resolvedSelectedTracks);
        }

        RoomRuntimeState state = new(
            result.RoomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds)
        {
            ProviderType = normalizedProvider,
            ExternalPlaylistId = normalizedPlaylistId,
            PlaylistTrackIds = playlistTrackIds,
            AutoAdvanceEnabled = autoAdvance,
            SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(summaryDurationMs)
        };

        _rooms[result.RoomCode] = state;
        await BindHostConnectionAsync(state, connectionId, cancellationToken);
        return result;
    }

    public async Task SetAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool enabled,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            bool wasEnabled = state.AutoAdvanceEnabled;
            state.AutoAdvanceEnabled = enabled;
            state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(summaryDurationMs);
            state.IsAutoAdvancing = false;
            if (enabled && !wasEnabled && state.Status == RoomStatus.RoundSummary)
            {
                state.RoundSummaryEnteredAtUtc = _timeProvider.GetUtcNow();
            }
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await _roomDirectory.JoinRoomAsHostWithMetadataAsync(
                roomCode,
                hostToken,
                callerUserId,
                cancellationToken);

        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);

        await UnbindIfChangedAsync(connectionId, dbSnapshot.RoomCode, isHost: true, playerSessionId: null, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            ApplyMusicSourceIfMissingUnderLock(state, musicSource);
            return BindJoinedHostUnderLock(state, callerUserId, hostTokenHash, connectionId, dbSnapshot.TopPlayers);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await _roomDirectory.RecoverHostTokenWithMetadataAsync(roomCode, callerUserId, cancellationToken);

        string newHash = SecurityGuards.HashHostToken(credentials.HostToken);
        if (_stateStore is InMemoryRoomStateStore inMemoryStore)
        {
            inMemoryStore.UpdateHostTokenHash(credentials.RoomCode, newHash);
        }

        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, newHash, musicSource);

        await UnbindIfChangedAsync(connectionId, credentials.RoomCode, isHost: true, playerSessionId: null, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            ApplyMusicSourceIfMissingUnderLock(state, musicSource);
            RoomSyncSnapshotDto snapshot = BindJoinedHostUnderLock(state, callerUserId, newHash, connectionId, dbSnapshot.TopPlayers);
            return (credentials, snapshot);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    private RoomSyncSnapshotDto BindJoinedHostUnderLock(
        RoomRuntimeState state,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        IReadOnlyList<PlayerSummaryDto> fallbackTopPlayers)
    {
        state.HostUserId = callerUserId;
        state.HostTokenHash = hostTokenHash;
        state.HostConnectionIds.Add(connectionId);
        state.HostDisconnectedAtUtc = null;
        if (state.Status == RoomStatus.Playing)
        {
            state.LastHostHeartbeatUtc = _timeProvider.GetUtcNow();
        }

        _connections[connectionId] = new ConnectionBinding(state.RoomCode, IsHost: true, PlayerSessionId: null);
        return state.BuildSyncSnapshot(
            callerPlayerSessionId: null,
            includeHostPlayback: true,
            nowUtc: _timeProvider.GetUtcNow(),
            fallbackTopPlayers: fallbackTopPlayers);
    }

    public async Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        PlayerJoinResult directoryResult = await _roomDirectory.JoinRoomAsPlayerAsync(
            roomCode,
            playerSessionId,
            userId,
            displayName,
            cancellationToken);

        string normalizedCode = directoryResult.Snapshot.RoomCode;
        string normalizedSid = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string sanitizedName = PostgresRoomDirectoryService.NormalizeDisplayName(displayName, "Player");

        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        await UnbindIfChangedAsync(connectionId, normalizedCode, isHost: false, normalizedSid, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            ApplyMusicSourceIfMissingUnderLock(state, directoryResult.MusicSource);

            bool duplicateInMemory = state.PlayersBySessionId.Values.Any(p =>
                !string.Equals(p.PlayerSessionId, normalizedSid, StringComparison.Ordinal) &&
                string.Equals(p.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
            if (duplicateInMemory)
            {
                throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (!state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
            {
                player = new RoomPlayerState
                {
                    PlayerSessionId = normalizedSid,
                    PublicPlayerId = directoryResult.CallerPublicPlayerId,
                    UserId = userId,
                    DisplayName = sanitizedName,
                    TotalScore = directoryResult.Snapshot.CallerTotalScore,
                    IsConnected = true,
                    LastSeenUtc = now
                };
                state.PlayersBySessionId[normalizedSid] = player;
            }
            else
            {
                player.DisplayName = sanitizedName;
                player.UserId ??= userId;
                player.TotalScore = Math.Max(player.TotalScore, directoryResult.Snapshot.CallerTotalScore);
                player.IsConnected = true;
                player.LastSeenUtc = now;
            }

            player.ConnectionIds.Add(connectionId);
            _connections[connectionId] = new ConnectionBinding(normalizedCode, IsHost: false, normalizedSid);

            RoomSyncSnapshotDto liveSnapshot = state.BuildSyncSnapshot(
                callerPlayerSessionId: normalizedSid,
                includeHostPlayback: false,
                nowUtc: now);

            int activeCount = Math.Max(state.ActiveConnectedPlayerCount, directoryResult.ActivePlayerCount);
            return new PlayerJoinResult(
                liveSnapshot,
                activeCount,
                liveSnapshot.TopPlayers,
                player.PublicPlayerId);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (_rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state))
        {
            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (state.HostUserId != Guid.Empty)
                {
                    if (state.HostUserId != callerUserId)
                    {
                        throw new InvalidOperationException("Room not found or caller is not the room host.");
                    }

                    IReadOnlyList<PlayerSummaryDto> ordered = state.PlayersBySessionId.Values
                        .Where(p => p.IsConnected)
                        .OrderByDescending(p => p.TotalScore)
                        .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(p => p.LastSeenUtc)
                        .ThenBy(p => p.PublicPlayerId)
                        .Select(p => p.ToSummaryDto())
                        .ToArray();

                    return PostgresRoomDirectoryService.BuildPageFromSortedRoster(
                        state.RoomCode,
                        ordered,
                        page,
                        pageSize);
                }
            }
            finally
            {
                state.SyncLock.Release();
            }
        }

        return await _roomDirectory.GetRoomPlayersPageAsync(normalizedCode, callerUserId, page, pageSize, cancellationToken);
    }

    public async Task LinkClaimedPlayerSessionAsync(
        string normalizedPlayerSessionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        string normalizedSid = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);

        foreach (RoomRuntimeState state in _rooms.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool updated = false;
            int activePlayerCount = 0;
            IReadOnlyList<PlayerSummaryDto>? topPlayers = null;

            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
                {
                    Guid? previousUserId = player.UserId;
                    player.UserId ??= userId;
                    if (!previousUserId.HasValue && player.UserId.HasValue)
                    {
                        updated = true;
                        activePlayerCount = state.ActiveConnectedPlayerCount;
                        topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
                    }
                }
            }
            finally
            {
                state.SyncLock.Release();
            }

            if (updated)
            {
                await _hubContext.Clients
                    .Group(GameGroupNames.HostGroup(state.RoomCode))
                    .RoomRosterUpdated(activePlayerCount, topPlayers!);
            }
        }
    }

    public Task StartNextRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(hostToken))
        {
            throw new InvalidOperationException("Host token is required.");
        }

        return StartNextRoundCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);
    }

    private async Task StartNextRoundCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        string normalizedCode = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);

        _rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state);
        int nextRoundNumber = 1;
        RoomStatus previousStatus = RoomStatus.Lobby;
        string roomProviderType = "local";
        IReadOnlyCollection<Guid>? allowedTrackIds = null;

        if (state is not null)
        {
            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (!allowAutoAdvance)
                {
                    if (state.HostUserId != Guid.Empty &&
                        (state.HostUserId != hostUserId || !SecurityGuards.VerifyHostToken(hostToken, state.HostTokenHash)))
                    {
                        throw new InvalidOperationException("Invalid host credentials for this room.");
                    }

                    if (state.IsAutoAdvancing)
                    {
                        throw new InvalidOperationException("Round transition is already in progress.");
                    }
                }

                if (state.IsStartingRound)
                {
                    throw new InvalidOperationException("Round transition is already in progress.");
                }

                if (state.Status is not (RoomStatus.Lobby or RoomStatus.RoundSummary))
                {
                    throw new InvalidOperationException($"Cannot start next round while room status is {state.Status}.");
                }

                if (state.CurrentRoundNumber >= state.TotalRounds)
                {
                    throw new InvalidOperationException("All rounds in this game have already been played.");
                }

                previousStatus = state.Status;
                nextRoundNumber = state.CurrentRoundNumber + 1;
                roomProviderType = string.IsNullOrWhiteSpace(state.ProviderType) ? "local" : state.ProviderType;
                allowedTrackIds = state.PlaylistTrackIds;
                state.IsStartingRound = true;
                state.RoundSummaryEnteredAtUtc = null;
            }
            finally
            {
                state.SyncLock.Release();
            }
        }

        StartedRoundRecord started;
        SelectedTrack resolvedTrack;
        try
        {
            started = allowAutoAdvance
                ? await _stateStore.StartRoundForAutoAdvanceAsync(
                    normalizedCode,
                    hostUserId,
                    nextRoundNumber,
                    maskedInitial: string.Empty,
                    roomProviderType,
                    allowedTrackIds,
                    cancellationToken)
                : await _stateStore.StartRoundAsync(
                    normalizedCode,
                    hostUserId,
                    hostToken!,
                    nextRoundNumber,
                    maskedInitial: string.Empty,
                    roomProviderType,
                    allowedTrackIds,
                    cancellationToken);

            resolvedTrack = started.Track;
            if (_providerRegistry is not null &&
                _providerRegistry.TryGetProvider(started.Track.ProviderType, out IMusicProvider? activeProvider))
            {
                ResolvePlaybackOutcome playbackOutcome = await activeProvider.ResolvePlaybackAsync(
                    started.Track,
                    CancellationToken.None);

                resolvedTrack = playbackOutcome switch
                {
                    PlaybackResolutionSuccess success => started.Track with
                    {
                        ProviderType = success.Playback.ProviderType,
                        PlaybackUri = success.Playback.PlaybackUri,
                        StartOffsetMs = success.Playback.StartOffsetMs,
                        DurationMs = success.Playback.DurationMs
                    },
                    PlaybackUnavailable unavailable => throw new InvalidOperationException(unavailable.Reason)
                };
            }
        }
        catch
        {
            if (state is not null)
            {
                await state.SyncLock.WaitAsync(CancellationToken.None);
                try
                {
                    state.IsStartingRound = false;
                    state.Status = previousStatus;
                }
                finally
                {
                    state.SyncLock.Release();
                }
            }

            throw;
        }

        string cleanTitle = string.IsNullOrWhiteSpace(resolvedTrack.CleanTitle)
            ? TitleSanitizer.Sanitize(resolvedTrack.RawTitle)
            : resolvedTrack.CleanTitle;

        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
            cleanTitle,
            resolvedTrack.ArtistName,
            resolvedTrack.DurationMs,
            new Random(started.RevealSeed));

        RoomRoundConfig roundConfig = new(
            started.RoundId,
            started.RoundNumber,
            resolvedTrack.TrackId,
            resolvedTrack.ProviderType,
            resolvedTrack.PlaybackUri,
            resolvedTrack.RawTitle,
            cleanTitle,
            resolvedTrack.ArtistName,
            resolvedTrack.AlbumArtUrl,
            resolvedTrack.StartOffsetMs,
            resolvedTrack.DurationMs,
            started.RevealSeed,
            schedule.InitialTitleMask,
            schedule.InitialArtistMask,
            schedule);

        state ??= _rooms.GetOrAdd(
            normalizedCode,
            code => new RoomRuntimeState(
                code,
                hostUserId,
                "Host",
                string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
                started.TotalRounds));

        await state.SyncLock.WaitAsync(CancellationToken.None);
        try
        {
            if (state.HostUserId == Guid.Empty)
            {
                state.HostUserId = hostUserId;
                if (!string.IsNullOrWhiteSpace(hostToken))
                {
                    state.HostTokenHash = SecurityGuards.HashHostToken(hostToken);
                }
            }

            state.IsStartingRound = false;
            state.InitializeRoundState(roundConfig, RoomStatus.Buffering);
            state.LastHostHeartbeatUtc = _timeProvider.GetUtcNow();
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _hubContext.Clients
            .Group(GameGroupNames.HostGroup(normalizedCode))
            .LoadTrack(
                roundConfig.RoundId,
                roundConfig.ProviderType,
                roundConfig.PlaybackUri,
                roundConfig.StartOffsetMs,
                roundConfig.DurationMs);
    }

    public async Task ConfirmPlaybackStartedAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        int roundNumber;
        int totalRounds;
        string initialTitleMask;
        string initialArtistMask;
        int durationMs;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);

            if (state.Status != RoomStatus.Buffering || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
            {
                throw new InvalidOperationException("Round is not awaiting playback confirmation.");
            }

            state.StartedAtUtc = now;
            state.PausedAtUtc = null;
            state.PausedDurationMs = 0;
            state.DriftAdjustmentMs = 0;
            state.LastKnownAudioOffsetMs = 0;
            state.LastHostHeartbeatUtc = now;
            state.HostDisconnectedAtUtc = null;
            state.Status = RoomStatus.Playing;

            roundNumber = state.CurrentRoundNumber;
            totalRounds = state.TotalRounds;
            initialTitleMask = state.CurrentRound.InitialTitleMask;
            initialArtistMask = state.CurrentRound.InitialArtistMask;
            durationMs = state.CurrentRound.DurationMs;
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _stateStore.MarkPlaybackStartedAsync(state.RoomCode, roundId, now, cancellationToken);

        await _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(state.RoomCode), GameGroupNames.PlayersGroup(state.RoomCode))
            .RoundStarted(roundId, roundNumber, totalRounds, initialTitleMask, initialArtistMask, durationMs);
    }

    public async Task SyncPlaybackTimeAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        bool driftAdjusted = false;
        int driftAdjustmentMs = 0;
        int lastKnownAudioOffsetMs = 0;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);

            if (state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
            {
                throw new InvalidOperationException("Round ID does not match the active round.");
            }

            if (state.Status != RoomStatus.Playing)
            {
                return;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            driftAdjusted = state.TryAdjustDrift(audioCurrentTimeMs, now, out _);
            driftAdjustmentMs = (int)Math.Clamp(state.DriftAdjustmentMs, int.MinValue, int.MaxValue);
            lastKnownAudioOffsetMs = state.LastKnownAudioOffsetMs;
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (driftAdjusted)
        {
            await _stateStore.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                driftAdjustmentMs,
                lastKnownAudioOffsetMs,
                cancellationToken);
        }
    }

    public async Task ResumePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        int elapsedMs;
        int pausedDurationMs;
        bool driftAdjusted;
        int driftAdjustmentMs;
        int lastKnownAudioOffsetMs;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);

            if (state.Status != RoomStatus.Paused || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
            {
                throw new InvalidOperationException("Round is not paused.");
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (state.PausedAtUtc.HasValue)
            {
                long pauseDelta = Math.Max(0L, (long)Math.Floor((now - state.PausedAtUtc.Value).TotalMilliseconds));
                state.PausedDurationMs += pauseDelta;
            }

            state.PausedAtUtc = null;
            state.HostDisconnectedAtUtc = null;
            state.LastHostHeartbeatUtc = now;
            state.Status = RoomStatus.Playing;

            driftAdjusted = state.TryAdjustDrift(audioCurrentTimeMs, now, out _);
            elapsedMs = state.ComputeEffectiveElapsedMs(now);
            pausedDurationMs = (int)Math.Clamp(state.PausedDurationMs, 0, int.MaxValue);
            driftAdjustmentMs = (int)Math.Clamp(state.DriftAdjustmentMs, int.MinValue, int.MaxValue);
            lastKnownAudioOffsetMs = state.LastKnownAudioOffsetMs;
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _stateStore.MarkRoundResumedAsync(
            state.RoomCode,
            roundId,
            pausedDurationMs,
            lastKnownAudioOffsetMs,
            cancellationToken);

        if (driftAdjusted)
        {
            await _stateStore.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                driftAdjustmentMs,
                lastKnownAudioOffsetMs,
                cancellationToken);
        }

        await _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(state.RoomCode), GameGroupNames.PlayersGroup(state.RoomCode))
            .RoundResumed(roundId, elapsedMs);
    }

    public Task FinishGameAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        FinishGameCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);

    private async Task FinishGameCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        int totalRounds;
        IReadOnlyList<PlayerSummaryDto> finalLeaderboard;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            if (!allowAutoAdvance)
            {
                VerifyHostCredentials(state, hostUserId, hostToken!);
                if (state.IsStartingRound || state.IsAutoAdvancing)
                {
                    throw new InvalidOperationException("Round transition is already in progress.");
                }
            }

            if (state.Status != RoomStatus.RoundSummary)
            {
                throw new InvalidOperationException($"Cannot finish game while room status is {state.Status}.");
            }

            state.Status = RoomStatus.Finished;
            state.RoundSummaryEnteredAtUtc = null;
            state.IsAutoAdvancing = false;
            totalRounds = state.TotalRounds;
            finalLeaderboard = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _stateStore.FinishRoomAsync(state.RoomCode, cancellationToken);

        await _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(state.RoomCode), GameGroupNames.PlayersGroup(state.RoomCode))
            .GameEnded(totalRounds, finalLeaderboard);
    }

    /// <summary>
    /// Hot-path guess evaluation. Never performs synchronous or blocking database I/O.
    /// </summary>
    public async Task SubmitGuessAsync(
        string roomCode,
        string playerSessionId,
        Guid roundId,
        string guessText,
        IGameClient? caller = null,
        string? connectionId = null,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        string normalizedSid = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);
        IGameClient targetCaller = caller
            ?? (connectionId is not null
                ? _hubContext.Clients.Client(connectionId)
                : throw new ArgumentException("Either caller or connectionId must be provided."));

        GuessOutcome outcome;
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            outcome = EvaluateGuessUnderLock(state, normalizedSid, roundId, guessText);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await (outcome switch
        {
            GuessRejectedOutcome rejected => targetCaller.GuessRejected(
                roundId,
                rejected.Reason,
                rejected.CooldownRemainingMs),
            GuessAcceptedOutcome accepted => DispatchAcceptedGuessAsync(state.RoomCode, roundId, targetCaller, accepted)
        });
    }

    private GuessOutcome EvaluateGuessUnderLock(
        RoomRuntimeState state,
        string normalizedSid,
        Guid roundId,
        string guessText)
    {
        RoomRoundConfig? round = state.CurrentRound;
        if (round is null || round.RoundId != roundId)
        {
            return new GuessRejectedOutcome("RoundMismatch");
        }

        if (state.Status == RoomStatus.Paused)
        {
            return new GuessRejectedOutcome("RoomPaused");
        }

        if (state.Status != RoomStatus.Playing)
        {
            return new GuessRejectedOutcome("RoundNotPlaying");
        }

        if (!state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
        {
            return new GuessRejectedOutcome("PlayerNotInRoom");
        }

        if (state.HasPlayerSolvedBoth(normalizedSid))
        {
            return new GuessRejectedOutcome("AlreadySolved");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int remainingCooldown = state.GetRemainingWrongGuessCooldownMs(normalizedSid, now);
        if (remainingCooldown > 0)
        {
            return new GuessRejectedOutcome("Cooldown", remainingCooldown);
        }

        bool solvedTitle = state.SolvedTitlePlayers.ContainsKey(normalizedSid);
        bool solvedArtist = state.SolvedArtistPlayers.ContainsKey(normalizedSid);
        bool matchesTitle = GuessMatcher.IsMatch(guessText, round.CleanTitle);
        bool matchesArtist = GuessMatcher.IsArtistMatch(guessText, round.ArtistName);

        RevealTarget matchedTarget;
        if (!solvedTitle && matchesTitle)
        {
            matchedTarget = RevealTarget.Title;
        }
        else if (!solvedArtist && matchesArtist)
        {
            matchedTarget = RevealTarget.Artist;
        }
        else if (solvedTitle && matchesTitle)
        {
            return new GuessRejectedOutcome("AlreadySolvedTitle");
        }
        else if (solvedArtist && matchesArtist)
        {
            return new GuessRejectedOutcome("AlreadySolvedArtist");
        }
        else
        {
            state.RecordWrongGuessAttempt(normalizedSid, now);
            return new GuessRejectedOutcome("WrongGuess", RoomRuntimeState.WrongGuessCooldownMs);
        }

        int solveTimeMs = state.ComputeEffectiveElapsedMs(now);
        int pointsAwarded = ScoreCalculator.CalculatePartPoints(solveTimeMs, round.DurationMs);
        player.TotalScore += pointsAwarded;
        player.LastRoundPoints = (player.LastRoundPoints ?? 0) + pointsAwarded;
        player.LastSeenUtc = now;

        Dictionary<string, RoundSolveRecord> targetSolves = matchedTarget == RevealTarget.Artist
            ? state.SolvedArtistPlayers
            : state.SolvedTitlePlayers;

        int totalScore = player.TotalScore;
        int rankInRound = targetSolves.Count + 1;
        Guid publicPlayerId = player.PublicPlayerId;
        string displayName = player.DisplayName;
        bool fullySolved = matchedTarget == RevealTarget.Title ? solvedArtist : solvedTitle;
        string wireTarget = matchedTarget.ToWire();

        targetSolves[normalizedSid] = new RoundSolveRecord(
            normalizedSid,
            publicPlayerId,
            player.UserId,
            displayName,
            solveTimeMs,
            pointsAwarded,
            totalScore,
            rankInRound,
            now);

        _ = _solveEventSink.TryEnqueue(new RoundSolveEvent(
            roundId,
            state.RoomCode,
            state.CurrentRoundNumber,
            normalizedSid,
            player.UserId,
            displayName,
            solveTimeMs,
            pointsAwarded,
            totalScore,
            now,
            wireTarget));

        return new GuessAcceptedOutcome(
            matchedTarget,
            pointsAwarded,
            totalScore,
            rankInRound,
            publicPlayerId,
            displayName,
            solveTimeMs,
            fullySolved);
    }

    private async Task DispatchAcceptedGuessAsync(
        string roomCode,
        Guid roundId,
        IGameClient targetCaller,
        GuessAcceptedOutcome accepted)
    {
        string targetWire = accepted.Target.ToWire();
        await targetCaller.GuessAccepted(
            roundId,
            targetWire,
            accepted.PointsAwarded,
            accepted.TotalScore,
            accepted.RankInRound,
            accepted.FullySolved);
        await _hubContext.Clients
            .Group(GameGroupNames.HostGroup(roomCode))
            .PlayerSolvedNotification(
                accepted.PublicPlayerId,
                accepted.DisplayName,
                targetWire,
                accepted.PointsAwarded,
                accepted.TotalScore,
                accepted.SolveTimeMs,
                accepted.FullySolved);
    }

    public async Task HandleDisconnectAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        if (!_connections.TryRemove(connectionId, out ConnectionBinding? binding))
        {
            return;
        }

        if (!_rooms.TryGetValue(binding.RoomCode, out RoomRuntimeState? state))
        {
            return;
        }

        string? disconnectedPlayerSid = null;
        int activePlayerCount = 0;
        IReadOnlyList<PlayerSummaryDto>? topPlayers = null;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            if (binding.IsHost)
            {
                state.HostConnectionIds.Remove(connectionId);
                if (state.HostConnectionIds.Count == 0 && state.Status == RoomStatus.Playing)
                {
                    state.HostDisconnectedAtUtc ??= _timeProvider.GetUtcNow();
                }
            }
            else if (binding.PlayerSessionId is not null &&
                     state.PlayersBySessionId.TryGetValue(binding.PlayerSessionId, out RoomPlayerState? player))
            {
                player.ConnectionIds.Remove(connectionId);
                if (player.ConnectionIds.Count == 0)
                {
                    player.IsConnected = false;
                    player.LastSeenUtc = _timeProvider.GetUtcNow();
                    disconnectedPlayerSid = player.PlayerSessionId;
                    activePlayerCount = state.ActiveConnectedPlayerCount;
                    topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (disconnectedPlayerSid is not null)
        {
            await _stateStore.UpdatePlayerConnectionAsync(
                binding.RoomCode,
                disconnectedPlayerSid,
                isConnected: false,
                cancellationToken);

            await _hubContext.Clients
                .Group(GameGroupNames.HostGroup(binding.RoomCode))
                .RoomRosterUpdated(activePlayerCount, topPlayers!);
        }
    }

    /// <summary>
    /// Executes one 250ms tick across all active rooms concurrently. Zero synchronous DB I/O; only dispatches
    /// memory-computed deltas and round-boundary transitions.
    /// </summary>
    public async Task ProcessTickAsync(CancellationToken cancellationToken = default)
    {
        RoomRuntimeState? singleRoom = null;
        bool singleIsSummary = false;
        List<Task>? tickTasks = null;

        foreach (RoomRuntimeState state in _rooms.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isPlaying = state.Status == RoomStatus.Playing;
            bool isAutoSummary = !isPlaying && state.Status == RoomStatus.RoundSummary && state.AutoAdvanceEnabled;
            if (!isPlaying && !isAutoSummary)
            {
                continue;
            }

            if (singleRoom is null)
            {
                singleRoom = state;
                singleIsSummary = isAutoSummary;
            }
            else
            {
                tickTasks ??=
                [
                    singleIsSummary
                        ? ProcessSummaryTickSafeAsync(singleRoom, cancellationToken)
                        : ProcessRoomTickSafeAsync(singleRoom, cancellationToken)
                ];
                tickTasks.Add(
                    isAutoSummary
                        ? ProcessSummaryTickSafeAsync(state, cancellationToken)
                        : ProcessRoomTickSafeAsync(state, cancellationToken));
            }
        }

        if (tickTasks is not null)
        {
            await Task.WhenAll(tickTasks);
        }
        else if (singleRoom is not null)
        {
            await (singleIsSummary
                ? ProcessSummaryTickSafeAsync(singleRoom, cancellationToken)
                : ProcessRoomTickSafeAsync(singleRoom, cancellationToken));
        }
    }

    private async Task ProcessRoomTickSafeAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        try
        {
            await ProcessRoomTickAsync(state, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while ticking room {RoomCode}.", state.RoomCode);
        }
    }

    private async Task ProcessSummaryTickSafeAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        SummaryTickOutcome outcome;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            outcome = EvaluateSummaryTickUnderLock(state, now);
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (outcome is DeferSummaryAction)
        {
            return;
        }

        bool resetOnErrorOrAbort = false;
        try
        {
            await (outcome switch
            {
                DeferSummaryAction => Task.CompletedTask,
                FinishGameSummaryAction finish => FinishGameCoreAsync(
                    state.RoomCode,
                    finish.HostUserId,
                    hostToken: null,
                    allowAutoAdvance: true,
                    cancellationToken),
                AdvanceRoundSummaryAction advance => StartNextRoundCoreAsync(
                    state.RoomCode,
                    advance.HostUserId,
                    hostToken: null,
                    allowAutoAdvance: true,
                    cancellationToken)
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            resetOnErrorOrAbort = true;
            throw;
        }
        catch (Exception ex)
        {
            resetOnErrorOrAbort = true;
            _logger.LogError(ex, "Auto-advance failed for room {RoomCode}; backing off before retry.", state.RoomCode);
        }
        finally
        {
            if (resetOnErrorOrAbort)
            {
                await state.SyncLock.WaitAsync(CancellationToken.None);
                try
                {
                    if (state.Status == RoomStatus.RoundSummary)
                    {
                        state.RoundSummaryEnteredAtUtc = _timeProvider.GetUtcNow();
                    }

                    state.IsAutoAdvancing = false;
                }
                finally
                {
                    state.SyncLock.Release();
                }
            }
        }
    }

    private SummaryTickOutcome EvaluateSummaryTickUnderLock(RoomRuntimeState state, DateTimeOffset now)
    {
        if (state.Status != RoomStatus.RoundSummary ||
            !state.AutoAdvanceEnabled ||
            state.IsStartingRound ||
            state.IsAutoAdvancing ||
            !state.RoundSummaryEnteredAtUtc.HasValue)
        {
            return new DeferSummaryAction();
        }

        if ((now - state.RoundSummaryEnteredAtUtc.Value).TotalMilliseconds < state.SummaryDurationMs)
        {
            return new DeferSummaryAction();
        }

        bool shouldFinishGame = state.CurrentRoundNumber >= state.TotalRounds;
        if (!shouldFinishGame && state.HostConnectionIds.Count == 0)
        {
            state.RoundSummaryEnteredAtUtc = now;
            _logger.LogDebug("Deferring auto-advance for room {RoomCode} while no host connection is active.", state.RoomCode);
            return new DeferSummaryAction();
        }

        state.IsAutoAdvancing = true;
        return shouldFinishGame
            ? new FinishGameSummaryAction(state.HostUserId)
            : new AdvanceRoundSummaryAction(state.HostUserId);
    }

    /// <summary>
    /// Periodic (~2s) heartbeat persistence for active rooms plus abandoned-room crash recovery (>5s stale).
    /// </summary>
    public async Task ProcessHeartbeatAndRecoveryAsync(CancellationToken cancellationToken = default)
    {
        List<string> activeRoomCodes = [];
        foreach (RoomRuntimeState state in _rooms.Values)
        {
            if (state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused)
            {
                activeRoomCodes.Add(state.RoomCode);
            }
        }

        if (activeRoomCodes.Count > 0)
        {
            await _stateStore.UpdateHeartbeatsAsync(activeRoomCodes, _ownerInstanceId, cancellationToken);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            foreach (string code in activeRoomCodes)
            {
                if (_rooms.TryGetValue(code, out RoomRuntimeState? state))
                {
                    state.LastHeartbeatPersistedUtc = now;
                }
            }
        }

        bool isStartupSweep = Interlocked.Exchange(ref _hasCompletedStartupRecovery, 1) == 0;
        IReadOnlyList<RecoveredRoomRecord> claimed = await _stateStore.ClaimAbandonedActiveRoomsAsync(
            _ownerInstanceId,
            AbandonedRoomThreshold,
            includeOwnedOnStartup: isStartupSweep,
            cancellationToken);

        foreach (RecoveredRoomRecord recovered in claimed)
        {
            await ReconstructRecoveredRoomAsync(recovered, cancellationToken);
        }
    }

    private async Task ProcessRoomTickAsync(RoomRuntimeState state, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        RoomTickOutcome outcome;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            outcome = EvaluateRoomTickUnderLock(state, now);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await (outcome switch
        {
            NoTickAction => Task.CompletedTask,
            PauseRoundTickAction pause => DispatchPauseTickAsync(state.RoomCode, now, pause, cancellationToken),
            RevealCharactersTickAction reveal => BroadcastRevealChunksAsync(state.RoomCode, reveal.RoundId, reveal.Reveals),
            EndRoundTickAction end => DispatchEndRoundTickAsync(state.RoomCode, now, end, cancellationToken)
        });
    }

    private static RoomTickOutcome EvaluateRoomTickUnderLock(RoomRuntimeState state, DateTimeOffset now)
    {
        RoomRoundConfig? round = state.CurrentRound;
        if (state.Status != RoomStatus.Playing || round is null || !state.StartedAtUtc.HasValue)
        {
            return new NoTickAction();
        }

        int elapsedMs = state.ComputeEffectiveElapsedMs(now);

        if (!state.RoundEndDispatched && state.HaveAllActivePlayersSolved())
        {
            return TransitionToRoundSummaryUnderLock(state, round, now);
        }

        bool hostDisconnectExpired = state.HostDisconnectedAtUtc.HasValue &&
            (now - state.HostDisconnectedAtUtc.Value).TotalMilliseconds >= RoomRuntimeState.HostDisconnectGraceMs;

        DateTimeOffset heartbeatRef = state.LastHostHeartbeatUtc ?? state.StartedAtUtc.Value;
        bool heartbeatExpired = (now - heartbeatRef).TotalMilliseconds > RoomRuntimeState.HostHeartbeatTimeoutMs;

        if (hostDisconnectExpired || heartbeatExpired)
        {
            state.Status = RoomStatus.Paused;
            state.PausedAtUtc = now;
            return new PauseRoundTickAction(round.RoundId, elapsedMs, state.LastKnownAudioOffsetMs);
        }

        if (!state.RoundEndDispatched && elapsedMs >= round.DurationMs)
        {
            return TransitionToRoundSummaryUnderLock(state, round, now);
        }

        List<CharRevealDto>? pendingReveals = null;
        IReadOnlyList<RevealStep> steps = round.Schedule.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            RevealStep step = steps[i];
            if (step.AtMs > elapsedMs)
            {
                break;
            }

            if (state.TryApplyReveal(step.Target, step.Index, step.Char))
            {
                pendingReveals ??= [];
                pendingReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
            }
        }

        return pendingReveals is { Count: > 0 }
            ? new RevealCharactersTickAction(round.RoundId, pendingReveals)
            : new NoTickAction();
    }

    private static EndRoundTickAction TransitionToRoundSummaryUnderLock(
        RoomRuntimeState state,
        RoomRoundConfig round,
        DateTimeOffset now)
    {
        state.RoundEndDispatched = true;
        state.Status = RoomStatus.RoundSummary;
        state.PausedAtUtc = null;
        state.RoundSummaryEnteredAtUtc = now;
        state.IsAutoAdvancing = false;

        return new EndRoundTickAction(
            round.RoundId,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries));
    }

    private async Task DispatchPauseTickAsync(
        string roomCode,
        DateTimeOffset now,
        PauseRoundTickAction pause,
        CancellationToken cancellationToken)
    {
        await _stateStore.MarkRoundPausedAsync(
            roomCode,
            pause.RoundId,
            now,
            pause.LastKnownOffsetMs,
            cancellationToken);

        await _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(roomCode), GameGroupNames.PlayersGroup(roomCode))
            .RoundPaused(pause.RoundId, pause.ElapsedMs);
    }

    private async Task DispatchEndRoundTickAsync(
        string roomCode,
        DateTimeOffset now,
        EndRoundTickAction end,
        CancellationToken cancellationToken)
    {
        await _stateStore.CompleteRoundAsync(roomCode, end.RoundId, now, cancellationToken);
        await _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(roomCode), GameGroupNames.PlayersGroup(roomCode))
            .RoundEnded(end.RoundId, end.CleanTitle, end.ArtistName, end.AlbumArtUrl, end.Leaderboard);
    }

    private async Task ReconstructRecoveredRoomAsync(
        RecoveredRoomRecord recovered,
        CancellationToken cancellationToken)
    {
        bool addedNew = false;
        RoomRuntimeState state = _rooms.GetOrAdd(recovered.RoomCode, _ =>
        {
            addedNew = true;
            return new RoomRuntimeState(
                recovered.RoomCode,
                recovered.HostUserId,
                recovered.HostName,
                recovered.HostTokenHash,
                recovered.TotalRounds)
            {
                ProviderType = recovered.ProviderType,
                ExternalPlaylistId = recovered.ExternalPlaylistId,
                PlaylistTrackIds = recovered.PlaylistTrackIds,
                Status = recovered.Status,
                CurrentRoundNumber = recovered.CurrentRoundNumber
            };
        });

        List<CharRevealDto>? catchUpReveals = null;
        Guid roundId = Guid.Empty;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            // Skip if another caller or earlier recovery already hydrated CurrentRound cleanly.
            if (!addedNew && (state.CurrentRound is not null || recovered.CurrentRound is null))
            {
                return;
            }

            state.HostUserId = recovered.HostUserId;
            state.HostTokenHash = recovered.HostTokenHash;
            state.ProviderType = string.IsNullOrWhiteSpace(recovered.ProviderType) ? state.ProviderType : recovered.ProviderType;
            state.ExternalPlaylistId ??= recovered.ExternalPlaylistId;
            state.PlaylistTrackIds ??= recovered.PlaylistTrackIds;
            state.Status = recovered.Status;
            state.CurrentRoundNumber = recovered.CurrentRoundNumber;

            foreach (RecoveredRoomPlayer p in recovered.Players)
            {
                if (state.PlayersBySessionId.TryGetValue(p.PlayerSessionId, out RoomPlayerState? existingPlayer))
                {
                    existingPlayer.UserId ??= p.UserId;
                    existingPlayer.TotalScore = Math.Max(existingPlayer.TotalScore, p.TotalScore);
                }
                else
                {
                    state.PlayersBySessionId[p.PlayerSessionId] = new RoomPlayerState
                    {
                        PlayerSessionId = p.PlayerSessionId,
                        PublicPlayerId = p.PublicPlayerId,
                        UserId = p.UserId,
                        DisplayName = p.DisplayName,
                        TotalScore = p.TotalScore,
                        IsConnected = p.IsConnected,
                        LastSeenUtc = p.LastSeenUtc
                    };
                }
            }

            if (recovered.CurrentRound is not null)
            {
                RecoveredRoundRecord round = recovered.CurrentRound;
                roundId = round.RoundId;
                string cleanTitle = string.IsNullOrWhiteSpace(round.Track.CleanTitle)
                    ? TitleSanitizer.Sanitize(round.Track.RawTitle)
                    : round.Track.CleanTitle;

                CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
                    cleanTitle,
                    round.Track.ArtistName,
                    round.Track.DurationMs,
                    new Random(round.RevealSeed));

                RoomRoundConfig roundConfig = new(
                    round.RoundId,
                    round.RoundNumber,
                    round.Track.TrackId,
                    round.Track.ProviderType,
                    round.Track.PlaybackUri,
                    round.Track.RawTitle,
                    cleanTitle,
                    round.Track.ArtistName,
                    round.Track.AlbumArtUrl,
                    round.Track.StartOffsetMs,
                    round.Track.DurationMs,
                    round.RevealSeed,
                    schedule.InitialTitleMask,
                    schedule.InitialArtistMask,
                    schedule);

                state.InitializeRoundState(roundConfig, recovered.Status);
                state.StartedAtUtc = round.StartedAtUtc;
                state.PausedAtUtc = round.PausedAtUtc;
                state.PausedDurationMs = Math.Max(0, round.PausedDurationMs);
                state.DriftAdjustmentMs = round.DriftAdjustmentMs;
                state.LastKnownAudioOffsetMs = Math.Max(0, round.LastKnownAudioOffsetMs);
                state.LastHostHeartbeatUtc = now;

                if (recovered.Status == RoomStatus.Playing && state.HostConnectionIds.Count == 0)
                {
                    state.HostDisconnectedAtUtc = now;
                }

                int titleRank = 0;
                int artistRank = 0;
                foreach (RecoveredRoundSolve solve in recovered.CurrentRoundSolves)
                {
                    RevealTarget solveTarget = RevealTargetWire.FromWire(solve.SolveTarget);
                    int rank = solveTarget == RevealTarget.Artist ? ++artistRank : ++titleRank;
                    Dictionary<string, RoundSolveRecord> targetSolves = solveTarget == RevealTarget.Artist
                        ? state.SolvedArtistPlayers
                        : state.SolvedTitlePlayers;

                    state.PlayersBySessionId.TryGetValue(solve.PlayerSessionId, out RoomPlayerState? player);
                    Guid publicPlayerId = player?.PublicPlayerId ?? Guid.NewGuid();
                    string displayName = player?.DisplayName ?? "Player";
                    int totalScore = player?.TotalScore ?? solve.PointsAwarded;
                    if (player is not null)
                    {
                        player.LastRoundPoints = (player.LastRoundPoints ?? 0) + solve.PointsAwarded;
                    }

                    targetSolves[solve.PlayerSessionId] = new RoundSolveRecord(
                        solve.PlayerSessionId,
                        publicPlayerId,
                        solve.UserId,
                        displayName,
                        solve.SolveTimeMs,
                        solve.PointsAwarded,
                        totalScore,
                        rank,
                        solve.CreatedAtUtc);
                }

                int elapsedMs = state.ComputeEffectiveElapsedMs(now);
                IReadOnlyList<RevealStep> dueSteps = schedule.GetRevealedAtOrBefore(elapsedMs);
                foreach (RevealStep step in dueSteps)
                {
                    if (state.TryApplyReveal(step.Target, step.Index, step.Char))
                    {
                        catchUpReveals ??= [];
                        catchUpReveals.Add(new CharRevealDto(step.Index, step.Char, step.Target));
                    }
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        _logger.LogInformation(
            "Recovered abandoned room {RoomCode} (status={Status}, round={RoundNumber}) onto instance {InstanceId}.",
            recovered.RoomCode,
            recovered.Status,
            recovered.CurrentRoundNumber,
            _ownerInstanceId);

        if (catchUpReveals is { Count: > 0 } && roundId != Guid.Empty)
        {
            await BroadcastRevealChunksAsync(recovered.RoomCode, roundId, catchUpReveals);
        }
    }

    private async Task BroadcastRevealChunksAsync(
        string roomCode,
        Guid roundId,
        List<CharRevealDto> reveals)
    {
        IGameClient targets = _hubContext.Clients
            .Groups(GameGroupNames.HostGroup(roomCode), GameGroupNames.PlayersGroup(roomCode));

        for (int offset = 0; offset < reveals.Count; offset += RevealBatchChunkSize)
        {
            int count = Math.Min(RevealBatchChunkSize, reveals.Count - offset);
            CharRevealDto[] chunk = new CharRevealDto[count];
            reveals.CopyTo(offset, chunk, 0, count);
            await targets.RevealCharacters(roundId, chunk);
        }
    }

    private RoomRuntimeState GetOrCreateRoomFromSnapshot(
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource = null) =>
        _rooms.GetOrAdd(
            snapshot.RoomCode,
            code => new RoomRuntimeState(
                code,
                hostUserId,
                "Host",
                hostTokenHash,
                snapshot.TotalRounds)
            {
                ProviderType = string.IsNullOrWhiteSpace(musicSource?.ProviderType) ? "local" : musicSource.ProviderType,
                ExternalPlaylistId = musicSource?.ExternalPlaylistId,
                PlaylistTrackIds = musicSource?.PlaylistTrackIds,
                Status = snapshot.Status,
                CurrentRoundNumber = snapshot.RoundNumber
            });

    private static void ApplyMusicSourceIfMissingUnderLock(
        RoomRuntimeState state,
        RoomMusicSourceMetadata? musicSource)
    {
        if (musicSource is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(musicSource.ProviderType) &&
            string.Equals(state.ProviderType, "local", StringComparison.OrdinalIgnoreCase))
        {
            state.ProviderType = musicSource.ProviderType;
        }

        state.ExternalPlaylistId ??= musicSource.ExternalPlaylistId;
        state.PlaylistTrackIds ??= musicSource.PlaylistTrackIds;
    }

    private RoomRuntimeState RequireRoom(string roomCode)
    {
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        return _rooms.TryGetValue(normalized, out RoomRuntimeState? state)
            ? state
            : throw new InvalidOperationException($"Room '{normalized}' was not found.");
    }

    private static void VerifyHostCredentials(RoomRuntimeState state, Guid hostUserId, string hostToken)
    {
        if (state.HostUserId != hostUserId || !SecurityGuards.VerifyHostToken(hostToken, state.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }
    }

    private async Task BindHostConnectionAsync(
        RoomRuntimeState state,
        string connectionId,
        CancellationToken cancellationToken)
    {
        await UnbindIfChangedAsync(connectionId, state.RoomCode, isHost: true, playerSessionId: null, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            state.HostConnectionIds.Add(connectionId);
            state.HostDisconnectedAtUtc = null;
            _connections[connectionId] = new ConnectionBinding(state.RoomCode, IsHost: true, PlayerSessionId: null);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    private async Task UnbindIfChangedAsync(
        string connectionId,
        string targetRoomCode,
        bool isHost,
        string? playerSessionId,
        CancellationToken cancellationToken)
    {
        if (!_connections.TryGetValue(connectionId, out ConnectionBinding? existing))
        {
            return;
        }

        if (string.Equals(existing.RoomCode, targetRoomCode, StringComparison.Ordinal) &&
            existing.IsHost == isHost &&
            string.Equals(existing.PlayerSessionId, playerSessionId, StringComparison.Ordinal))
        {
            return;
        }

        await HandleDisconnectAsync(connectionId, cancellationToken);
    }

    public void Dispose()
    {
        foreach (RoomRuntimeState state in _rooms.Values)
        {
            state.Dispose();
        }

        _rooms.Clear();
        _connections.Clear();
    }
}
