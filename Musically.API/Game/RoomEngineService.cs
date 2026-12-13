using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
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

    private enum ConnectionRole
    {
        Host = 0,
        Display = 1,
        Player = 2
    }

    private sealed record ConnectionBinding(string RoomCode, ConnectionRole Role, string? PlayerSessionId);

    private readonly IRoomCreationStore _roomCreation;
    private readonly IRoomMembershipStore _roomMembership;
    private readonly IRoomRosterReader _roomRoster;
    private readonly IRoundStore _roundStore;
    private readonly IPlaybackStateStore _playbackState;
    private readonly IRoomLifecycleStore _roomLifecycle;
    private readonly IModerationStore _moderation;
    private readonly IPlayerPresenceStore _playerPresence;
    private readonly IRoomRecoveryStore _roomRecovery;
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
        IRoomCreationStore roomCreation,
        IRoomMembershipStore roomMembership,
        IRoomRosterReader roomRoster,
        IRoundStore roundStore,
        IPlaybackStateStore playbackState,
        IRoomLifecycleStore roomLifecycle,
        IModerationStore moderation,
        IPlayerPresenceStore playerPresence,
        IRoomRecoveryStore roomRecovery,
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        ILogger<RoomEngineService>? logger = null,
        TimeProvider? timeProvider = null,
        IMusicProviderRegistry? providerRegistry = null)
        : this(
            roomCreation,
            roomMembership,
            roomRoster,
            roundStore,
            playbackState,
            roomLifecycle,
            moderation,
            playerPresence,
            roomRecovery,
            solveEventSink,
            hubContext,
            logger,
            timeProvider,
            ResolveOwnerInstanceId(),
            providerRegistry)
    {
    }

    public RoomEngineService(
        IRoomCreationStore roomCreation,
        IRoomMembershipStore roomMembership,
        IRoomRosterReader roomRoster,
        IRoundStore roundStore,
        IPlaybackStateStore playbackState,
        IRoomLifecycleStore roomLifecycle,
        IModerationStore moderation,
        IPlayerPresenceStore playerPresence,
        IRoomRecoveryStore roomRecovery,
        ISolveEventSink solveEventSink,
        IHubContext<GameHub, IGameClient> hubContext,
        ILogger<RoomEngineService>? logger,
        TimeProvider? timeProvider,
        string ownerInstanceId,
        IMusicProviderRegistry? providerRegistry = null)
    {
        _roomCreation = roomCreation;
        _roomMembership = roomMembership;
        _roomRoster = roomRoster;
        _roundStore = roundStore;
        _playbackState = playbackState;
        _roomLifecycle = roomLifecycle;
        _moderation = moderation;
        _playerPresence = playerPresence;
        _roomRecovery = roomRecovery;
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
        CancellationToken cancellationToken = default) =>
        await CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            connectionId,
            autoAdvance,
            summaryDurationMs,
            providerType,
            externalPlaylistId,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance,
        int summaryDurationMs,
        string providerType,
        string? externalPlaylistId,
        int songsPerRound,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode = ScoringMode.Absolute,
        CancellationToken cancellationToken = default,
        bool endSongEarlyEnabled = true,
        int scoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs)
    {
        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(songsPerRound);
        int clampedSummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(summaryDurationMs);
        int validatedRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(scoreboardRevealIntervalMs);
        string normalizedDefaultProvider = _providerRegistry?.NormalizeProviderType(providerType)
            ?? (string.IsNullOrWhiteSpace(providerType) ? "local" : providerType.Trim().ToLowerInvariant());
        string? normalizedDefaultPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();

        Dictionary<int, RoundConfigInputDto> configByRound = new();
        if (roundConfigs is { Count: > 0 })
        {
            foreach (RoundConfigInputDto cfg in roundConfigs)
            {
                if (cfg.RoundNumber >= 1 && cfg.RoundNumber <= clampedRounds)
                {
                    configByRound[cfg.RoundNumber] = cfg;
                }
            }
        }

        Dictionary<string, IReadOnlyList<ResolvedMusicTrack>> resolvedCache = new(StringComparer.Ordinal);
        HashSet<Guid> usedAcrossRounds = [];
        List<RoomRoundPlanSpec> roundPlanSpecs = new(clampedRounds);
        List<RoomRoundPlanState> roundPlanStates = new(clampedRounds);
        IReadOnlyList<SelectedTrack>? primarySelectedTracks = null;
        IReadOnlyList<Guid>? primaryPlaylistTrackIds = null;

        for (int roundIdx = 1; roundIdx <= clampedRounds; roundIdx++)
        {
            configByRound.TryGetValue(roundIdx, out RoundConfigInputDto? roundCfg);
            string roundProvider = roundCfg is not null && !string.IsNullOrWhiteSpace(roundCfg.ProviderType)
                ? (_providerRegistry?.NormalizeProviderType(roundCfg.ProviderType)
                    ?? roundCfg.ProviderType.Trim().ToLowerInvariant())
                : normalizedDefaultProvider;
            string? roundPlaylistId = roundCfg is not null
                ? (string.IsNullOrWhiteSpace(roundCfg.ExternalPlaylistId) ? normalizedDefaultPlaylistId : roundCfg.ExternalPlaylistId.Trim())
                : normalizedDefaultPlaylistId;
            string? roundPlaylistName = !string.IsNullOrWhiteSpace(roundCfg?.PlaylistName)
                ? roundCfg.PlaylistName.Trim()
                : null;
            int configuredSongs = roundCfg?.SongsPerRound.HasValue == true
                ? GameGroupNames.ClampSongsPerRound(roundCfg.SongsPerRound.Value)
                : clampedSongsPerRound;

            int effectiveSongs = configuredSongs;
            bool isCapped = false;
            IReadOnlyList<Guid>? roundTrackIds = null;
            List<Guid> roundQueuedIds = [];

            if (_providerRegistry is not null)
            {
                string cacheKey = $"{roundProvider}:{roundPlaylistId ?? string.Empty}";
                if (!resolvedCache.TryGetValue(cacheKey, out IReadOnlyList<ResolvedMusicTrack>? resolvedList))
                {
                    IMusicProvider provider = _providerRegistry.GetRequiredProvider(roundProvider);
                    ResolvePlaylistOutcome playlistOutcome = await provider.ResolvePlaylistTracksAsync(
                        hostUserId,
                        roundPlaylistId,
                        cancellationToken);

                    resolvedList = playlistOutcome switch
                    {
                        PlaylistResolutionSuccess success => success.Tracks,
                        PlaylistProviderNotConfigured notConfigured => throw new InvalidOperationException(notConfigured.Message),
                        PlaylistUserConnectionRequired connectionRequired => throw new InvalidOperationException(connectionRequired.Message),
                        PlaylistNotFoundOrInvalid notFound => throw new InvalidOperationException(notFound.Message),
                        PlaylistProviderError providerError => throw new InvalidOperationException(providerError.Message)
                    };

                    if (resolvedList.Count == 0)
                    {
                        throw new InvalidOperationException($"No tracks were resolved for Round {roundIdx} music source.");
                    }

                    resolvedCache[cacheKey] = resolvedList;
                }

                Guid[] distinctIds = resolvedList.Select(t => t.TrackId).Distinct().ToArray();
                if (distinctIds.Length == 0)
                {
                    throw new InvalidOperationException($"No distinct tracks were resolved for Round {roundIdx} music source.");
                }

                roundTrackIds = distinctIds;
                if (distinctIds.Length < configuredSongs)
                {
                    effectiveSongs = distinctIds.Length;
                    isCapped = true;
                }

                roundQueuedIds = RoomQueuePlanner.MaterializeRoundQueue(
                    distinctIds,
                    effectiveSongs,
                    usedAcrossRounds);

                if (roundIdx == 1)
                {
                    primarySelectedTracks = resolvedList.Select(t => t.ToSelectedTrack()).ToArray();
                    primaryPlaylistTrackIds = distinctIds;
                }
            }

            roundPlanSpecs.Add(new RoomRoundPlanSpec(
                roundIdx,
                roundProvider,
                roundPlaylistId,
                roundPlaylistName,
                configuredSongs,
                effectiveSongs,
                isCapped,
                roundTrackIds,
                roundQueuedIds.Count > 0 ? [.. roundQueuedIds] : null));

            roundPlanStates.Add(new RoomRoundPlanState
            {
                GameRoundNumber = roundIdx,
                ProviderType = roundProvider,
                ExternalPlaylistId = roundPlaylistId,
                PlaylistName = roundPlaylistName,
                PlaylistTrackIds = roundTrackIds,
                QueuedTrackIds = roundQueuedIds,
                ConfiguredSongsCount = configuredSongs,
                EffectiveSongsCount = effectiveSongs,
                IsCappedToPlaylist = isCapped
            });
        }

        IReadOnlyList<SelectedTrack>? allResolvedSelectedTracks = resolvedCache.Count > 0
            ? resolvedCache.Values
                .SelectMany(list => list)
                .DistinctBy(t => t.TrackId)
                .Select(t => t.ToSelectedTrack())
                .ToArray()
            : primarySelectedTracks;

        CreateRoomHierarchyOptions hierarchyOptions = new(
            clampedSongsPerRound,
            scoringMode,
            roundPlanSpecs,
            endSongEarlyEnabled,
            autoAdvance,
            clampedSummaryDurationMs,
            validatedRevealIntervalMs,
            allResolvedSelectedTracks);

        CreateRoomResultDto result = await _roomCreation.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            _ownerInstanceId,
            normalizedDefaultProvider,
            normalizedDefaultPlaylistId,
            primaryPlaylistTrackIds,
            hierarchyOptions,
            cancellationToken);

        string sanitizedHostName = RoomInputGuards.NormalizeDisplayName(hostName, "Host");
        string hostTokenHash = SecurityGuards.HashHostToken(result.HostToken);
        string displayToken = string.IsNullOrWhiteSpace(result.DisplayToken)
            ? SecurityGuards.GenerateHostToken()
            : result.DisplayToken;
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);
        if (string.IsNullOrWhiteSpace(result.DisplayToken))
        {
            await _roomLifecycle.UpdateDisplayTokenHashAsync(result.RoomCode, displayTokenHash, cancellationToken);
            result = result with { DisplayToken = displayToken };
        }

        RoomRuntimeState state = new(
            result.RoomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode)
        {
            DisplayToken = displayToken,
            DisplayTokenHash = displayTokenHash,
            ProviderType = normalizedDefaultProvider,
            ExternalPlaylistId = normalizedDefaultPlaylistId,
            PlaylistTrackIds = primaryPlaylistTrackIds,
            AutoAdvanceEnabled = autoAdvance,
            SummaryDurationMs = clampedSummaryDurationMs,
            EndSongEarlyEnabled = endSongEarlyEnabled,
            ScoreboardRevealIntervalMs = validatedRevealIntervalMs
        };
        state.RoundPlans.AddRange(roundPlanStates);
        if (allResolvedSelectedTracks is { Count: > 0 })
        {
            foreach (SelectedTrack track in allResolvedSelectedTracks)
            {
                state.TrackMetadataById[track.TrackId] = track;
            }
        }

        _rooms[result.RoomCode] = state;
        await BindHostConnectionAsync(state, connectionId, cancellationToken);
        return result;
    }

    public Task<DisplayTokenResultDto> GetDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        GetOrRotateDisplayTokenAsync(roomCode, hostUserId, hostToken, forceRotate: false, cancellationToken);

    public Task<DisplayTokenResultDto> RegenerateDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        GetOrRotateDisplayTokenAsync(roomCode, hostUserId, hostToken, forceRotate: true, cancellationToken);

    private async Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool forceRotate,
        CancellationToken cancellationToken)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        string activeToken;
        string? newHashToPersist = null;
        string[] revokedConnectionIds = [];

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            if (!forceRotate &&
                !string.IsNullOrWhiteSpace(state.DisplayToken) &&
                SecurityGuards.VerifyHostToken(state.DisplayToken, state.DisplayTokenHash))
            {
                return new DisplayTokenResultDto(state.RoomCode, state.DisplayToken);
            }

            activeToken = SecurityGuards.GenerateHostToken();
            string nextHash = SecurityGuards.HashHostToken(activeToken);
            state.DisplayToken = activeToken;
            state.DisplayTokenHash = nextHash;
            newHashToPersist = nextHash;

            if (state.DisplayConnectionIds.Count > 0)
            {
                revokedConnectionIds = state.DisplayConnectionIds.ToArray();
                state.DisplayConnectionIds.Clear();
                foreach (string revokedId in revokedConnectionIds)
                {
                    _connections.TryRemove(revokedId, out _);
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (newHashToPersist is not null)
        {
            await _roomLifecycle.UpdateDisplayTokenHashAsync(state.RoomCode, newHashToPersist, cancellationToken);
        }

        if (revokedConnectionIds.Length > 0)
        {
            string displayGroup = GameGroupNames.DisplayGroup(state.RoomCode);
            foreach (string revokedId in revokedConnectionIds)
            {
                await _hubContext.Clients.Client(revokedId).DisplayTokenRevoked(state.RoomCode);
                await _hubContext.Groups.RemoveFromGroupAsync(revokedId, displayGroup, cancellationToken);
            }
        }

        return new DisplayTokenResultDto(state.RoomCode, activeToken);
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string roomCode,
        string displayToken,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        RoomRuntimeState? state;
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers = null;

        if (_rooms.TryGetValue(normalizedCode, out RoomRuntimeState? existing))
        {
            bool hasInMemoryHash;
            await existing.SyncLock.WaitAsync(cancellationToken);
            try
            {
                hasInMemoryHash = !string.IsNullOrWhiteSpace(existing.DisplayTokenHash);
                if (hasInMemoryHash && !SecurityGuards.VerifyHostToken(displayToken, existing.DisplayTokenHash))
                {
                    throw new InvalidOperationException("Invalid or revoked stage display link.");
                }
            }
            finally
            {
                existing.SyncLock.Release();
            }

            if (hasInMemoryHash)
            {
                state = existing;
            }
            else
            {
                (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
                    await _roomMembership.JoinRoomAsDisplayWithMetadataAsync(normalizedCode, displayToken, cancellationToken);
                fallbackTopPlayers = dbSnapshot.TopPlayers;
                await existing.SyncLock.WaitAsync(cancellationToken);
                try
                {
                    ApplyMusicSourceIfMissingUnderLock(existing, musicSource);
                }
                finally
                {
                    existing.SyncLock.Release();
                }

                state = existing;
            }
        }
        else
        {
            (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
                await _roomMembership.JoinRoomAsDisplayWithMetadataAsync(normalizedCode, displayToken, cancellationToken);
            fallbackTopPlayers = dbSnapshot.TopPlayers;
            state = GetOrCreateRoomFromSnapshot(dbSnapshot, Guid.Empty, string.Empty, musicSource);
        }

        await UnbindIfChangedAsync(connectionId, state.RoomCode, ConnectionRole.Display, playerSessionId: null, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
            {
                throw new InvalidOperationException("Invalid or revoked stage display link.");
            }

            state.DisplayConnectionIds.Add(connectionId);
            _connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Display, PlayerSessionId: null);
            return state.BuildSyncSnapshot(
                callerPlayerSessionId: null,
                includeHostPlayback: false,
                nowUtc: _timeProvider.GetUtcNow(),
                fallbackTopPlayers: fallbackTopPlayers);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        if (_rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state))
        {
            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (!string.IsNullOrWhiteSpace(state.DisplayTokenHash))
                {
                    if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
                    {
                        throw new InvalidOperationException("Invalid or revoked stage display link.");
                    }

                    IReadOnlyList<PlayerSummaryDto> ordered = state.PlayersBySessionId.Values
                        .Where(p => p.IsConnected)
                        .OrderByDescending(p => p.TotalScore)
                        .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(p => p.LastSeenUtc)
                        .ThenBy(p => p.PublicPlayerId)
                        .Select(p => p.ToSummaryDto())
                        .ToArray();

                    return RoomInputGuards.BuildPageFromSortedRoster(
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

        return await _roomRoster.GetDisplayPlayersPageAsync(normalizedCode, displayToken, page, pageSize, cancellationToken);
    }

    public async Task SetAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool enabled,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        CancellationToken cancellationToken = default) =>
        _ = await UpdateRoomOptionsAsync(
            roomCode,
            hostUserId,
            hostToken,
            new UpdateRoomOptionsInputDto(
                AutoAdvanceEnabled: enabled,
                SummaryDurationMs: summaryDurationMs),
            cancellationToken);

    public async Task<RoomOptionsDto> UpdateRoomOptionsAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        UpdateRoomOptionsInputDto options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        int? validatedRevealMs = options.ScoreboardRevealIntervalMs.HasValue
            ? ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs.Value)
            : null;

        RoomRuntimeState state = RequireRoom(roomCode);
        RoomOptionsDto updatedOptions;
        RoomOptionsPersistenceRequest persistenceReq;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);

            if (options.ScoringMode.HasValue && options.ScoringMode.Value != state.ScoringMode)
            {
                if (state.Status != RoomStatus.Lobby)
                {
                    throw new InvalidOperationException("Scoring mode cannot be changed once the game has started.");
                }

                state.ScoringMode = options.ScoringMode.Value;
            }

            if (options.EndSongEarlyEnabled.HasValue)
            {
                state.EndSongEarlyEnabled = options.EndSongEarlyEnabled.Value;
            }

            if (validatedRevealMs.HasValue)
            {
                state.ScoreboardRevealIntervalMs = validatedRevealMs.Value;
            }

            bool wasAutoAdvance = state.AutoAdvanceEnabled;
            if (options.AutoAdvanceEnabled.HasValue)
            {
                state.AutoAdvanceEnabled = options.AutoAdvanceEnabled.Value;
            }

            if (options.SummaryDurationMs.HasValue)
            {
                state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(options.SummaryDurationMs.Value);
            }

            if (options.AutoAdvanceEnabled.HasValue || options.SummaryDurationMs.HasValue)
            {
                state.IsAutoAdvancing = false;
                if (state.AutoAdvanceEnabled &&
                    !wasAutoAdvance &&
                    state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary)
                {
                    DateTimeOffset now = _timeProvider.GetUtcNow();
                    state.RoundSummaryEnteredAtUtc = now;
                    if (state.ScoreboardRevealCompleted)
                    {
                        state.ScoreboardRevealCompletedAtUtc = now;
                    }
                }
            }

            updatedOptions = state.BuildRoomOptionsDto();
            persistenceReq = new RoomOptionsPersistenceRequest(
                state.RoomCode,
                updatedOptions.ScoringMode,
                updatedOptions.EndSongEarlyEnabled,
                updatedOptions.AutoAdvanceEnabled,
                updatedOptions.SummaryDurationMs,
                updatedOptions.ScoreboardRevealIntervalMs);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roomLifecycle.UpdateRoomOptionsAsync(persistenceReq, cancellationToken);
        await RoomBroadcastClients(state.RoomCode).RoomOptionsUpdated(updatedOptions);
        return updatedOptions;
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await _roomMembership.JoinRoomAsHostWithMetadataAsync(
                roomCode,
                hostToken,
                callerUserId,
                cancellationToken);

        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);

        await UnbindIfChangedAsync(connectionId, dbSnapshot.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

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
            await _roomMembership.RecoverHostTokenWithMetadataAsync(roomCode, callerUserId, cancellationToken);

        string newHash = SecurityGuards.HashHostToken(credentials.HostToken);

        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, newHash, musicSource);

        await UnbindIfChangedAsync(connectionId, credentials.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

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

        _connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null);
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
        string preNormalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string preNormalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        if (_rooms.TryGetValue(preNormalizedCode, out RoomRuntimeState? existingRoom))
        {
            await existingRoom.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (existingRoom.IsPlayerKicked(preNormalizedSid, userId))
                {
                    throw new InvalidOperationException("Removed from room");
                }
            }
            finally
            {
                existingRoom.SyncLock.Release();
            }
        }

        PlayerJoinResult directoryResult = await _roomMembership.JoinRoomAsPlayerAsync(
            roomCode,
            playerSessionId,
            userId,
            displayName,
            cancellationToken);

        string normalizedCode = directoryResult.Snapshot.RoomCode;
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string sanitizedName = RoomInputGuards.NormalizeDisplayName(displayName, "Player");

        RoomRuntimeState state = GetOrCreateRoomFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        await UnbindIfChangedAsync(connectionId, normalizedCode, ConnectionRole.Player, normalizedSid, cancellationToken);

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
            _connections[connectionId] = new ConnectionBinding(normalizedCode, ConnectionRole.Player, normalizedSid);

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
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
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

                    return RoomInputGuards.BuildPageFromSortedRoster(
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

        return await _roomRoster.GetRoomPlayersPageAsync(normalizedCode, callerUserId, page, pageSize, cancellationToken);
    }

    public async Task LinkClaimedPlayerSessionAsync(
        string normalizedPlayerSessionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);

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
                await HostAndDisplayClients(state.RoomCode)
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

    public Task StartNextSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        StartNextRoundAsync(roomCode, hostUserId, hostToken, cancellationToken);

    public async Task CompleteScoreboardRevealAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            if (!state.ScoreboardRevealCompleted)
            {
                state.ScoreboardRevealCompleted = true;
                state.ScoreboardRevealCompletedAtUtc = now;
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        await RoomBroadcastClients(state.RoomCode).ScoreboardRevealCompleted();
    }

    public async Task NotifyStageRevealCompletedAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayToken))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool shouldBroadcast = false;
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(state.DisplayTokenHash) ||
                !SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
            {
                throw new InvalidOperationException("Invalid or revoked stage display link.");
            }

            if (state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished &&
                !state.ScoreboardRevealCompleted)
            {
                state.ScoreboardRevealCompleted = true;
                state.ScoreboardRevealCompletedAtUtc = now;
                shouldBroadcast = true;
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (shouldBroadcast)
        {
            await RoomBroadcastClients(state.RoomCode).ScoreboardRevealCompleted();
        }
    }

    public async Task<RoomScoreboardsDto> GetRoomScoreboardsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            SummaryKind kind = state.Status switch
            {
                RoomStatus.SongSummary => SummaryKind.Song,
                RoomStatus.RoundSummary => SummaryKind.Round,
                RoomStatus.Finished => SummaryKind.Game,
                _ => state.CurrentSongNumber > 0 ? SummaryKind.Song : SummaryKind.Game
            };
            (_, RoomScoreboardsDto full) = state.BuildDualScoreboards(kind, state.Status, state.CurrentRound);
            return full;
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    private async Task StartNextRoundCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        _rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state);
        int nextRoundNumber = 1;
        int nextGameRoundNumber = 1;
        int nextSongNumber = 1;
        RoomStatus previousStatus = RoomStatus.Lobby;
        string roomProviderType = "local";
        IReadOnlyCollection<Guid>? allowedTrackIds = null;
        Guid? preferredTrackId = null;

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

                if (state.Status is not (RoomStatus.Lobby or RoomStatus.SongSummary or RoomStatus.RoundSummary))
                {
                    throw new InvalidOperationException($"Cannot start next round while room status is {state.Status}.");
                }

                if (state.CurrentGameRoundNumber == 0)
                {
                    nextGameRoundNumber = 1;
                    nextSongNumber = 1;
                }
                else
                {
                    int effectiveSongsInRound = state.GetEffectiveSongsInRound(state.CurrentGameRoundNumber);
                    if (state.CurrentSongNumber < effectiveSongsInRound)
                    {
                        nextGameRoundNumber = state.CurrentGameRoundNumber;
                        nextSongNumber = state.CurrentSongNumber + 1;
                    }
                    else
                    {
                        if (state.CurrentGameRoundNumber >= state.TotalRounds)
                        {
                            throw new InvalidOperationException("All rounds in this game have already been played.");
                        }

                        nextGameRoundNumber = state.CurrentGameRoundNumber + 1;
                        nextSongNumber = 1;
                    }
                }

                previousStatus = state.Status;
                nextRoundNumber = state.CurrentRoundNumber + 1;
                RoomRoundPlanState? roundPlan = state.GetRoundPlan(nextGameRoundNumber);
                roomProviderType = roundPlan is not null && !string.IsNullOrWhiteSpace(roundPlan.ProviderType)
                    ? roundPlan.ProviderType
                    : (string.IsNullOrWhiteSpace(state.ProviderType) ? "local" : state.ProviderType);
                allowedTrackIds = roundPlan?.PlaylistTrackIds ?? state.PlaylistTrackIds;
                if (roundPlan?.QueuedTrackIds is { Count: > 0 } queued &&
                    nextSongNumber - 1 >= 0 &&
                    nextSongNumber - 1 < queued.Count)
                {
                    preferredTrackId = queued[nextSongNumber - 1];
                }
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
                ? await _roundStore.StartRoundForAutoAdvanceAsync(
                    normalizedCode,
                    hostUserId,
                    nextRoundNumber,
                    nextGameRoundNumber,
                    nextSongNumber,
                    maskedInitial: string.Empty,
                    roomProviderType,
                    allowedTrackIds,
                    preferredTrackId,
                    cancellationToken)
                : await _roundStore.StartRoundAsync(
                    normalizedCode,
                    hostUserId,
                    hostToken!,
                    nextRoundNumber,
                    nextGameRoundNumber,
                    nextSongNumber,
                    maskedInitial: string.Empty,
                    roomProviderType,
                    allowedTrackIds,
                    preferredTrackId,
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

        int effectiveGameRound = started.GameRoundNumber > 0 ? started.GameRoundNumber : nextGameRoundNumber;
        int effectiveSongNum = started.SongNumber > 0 ? started.SongNumber : nextSongNumber;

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
            schedule,
            effectiveGameRound,
            effectiveSongNum);

        state ??= _rooms.GetOrAdd(
            normalizedCode,
            code => new RoomRuntimeState(
                code,
                hostUserId,
                "Host",
                string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
                started.TotalRounds));

        HostActiveSongDto? hostActiveSong;
        RoomQueueDto? updatedQueue = null;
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
            state.TrackMetadataById[resolvedTrack.TrackId] = resolvedTrack;
            RoomRoundPlanState? startedPlan = state.GetRoundPlan(effectiveGameRound);
            if (startedPlan is not null &&
                startedPlan.QueuedTrackIds.Count >= effectiveSongNum &&
                effectiveSongNum >= 1 &&
                startedPlan.QueuedTrackIds[effectiveSongNum - 1] != resolvedTrack.TrackId)
            {
                startedPlan.QueuedTrackIds[effectiveSongNum - 1] = resolvedTrack.TrackId;
            }

            state.InitializeRoundState(roundConfig, RoomStatus.Buffering);
            state.LastHostHeartbeatUtc = _timeProvider.GetUtcNow();
            hostActiveSong = state.BuildHostActiveSong();
            if (state.RoundPlans.Count > 0)
            {
                updatedQueue = BuildRoomQueueUnderLock(state);
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        IGameClient hostClient = _hubContext.Clients.Group(GameGroupNames.HostGroup(normalizedCode));
        await hostClient.LoadTrack(
            roundConfig.RoundId,
            roundConfig.ProviderType,
            roundConfig.PlaybackUri,
            roundConfig.StartOffsetMs,
            roundConfig.DurationMs);
        if (hostActiveSong is not null)
        {
            await hostClient.HostSongMetadataUpdated(hostActiveSong);
        }
        if (updatedQueue is not null)
        {
            await hostClient.RoomQueueUpdated(updatedQueue);
        }
    }

    public async Task<RoomQueueDto> GetUpcomingQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        List<Guid> missingIds = [];

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            CollectMissingTrackIdsUnderLock(state, missingIds, includePools: false);
            if (missingIds.Count == 0)
            {
                return BuildRoomQueueUnderLock(state);
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        await HydrateMissingTrackMetadataAsync(state, missingIds, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            return BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracksAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query = null,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        int clampedLimit = Math.Clamp(limit, 1, 50);
        string trimmedQuery = query?.Trim() ?? string.Empty;
        List<Guid> missingIds = [];
        List<Guid> poolIds = [];

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            if (plan.PlaylistTrackIds is { Count: > 0 })
            {
                poolIds.AddRange(plan.PlaylistTrackIds);
                foreach (Guid trackId in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(trackId))
                    {
                        missingIds.Add(trackId);
                    }
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (missingIds.Count > 0)
        {
            await HydrateMissingTrackMetadataAsync(state, missingIds, cancellationToken);
        }

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            HashSet<Guid> queuedSet = [.. plan.QueuedTrackIds];
            List<PlaylistTrackOptionDto> matches = [];

            foreach (Guid trackId in poolIds)
            {
                if (queuedSet.Contains(trackId))
                {
                    continue;
                }

                if (!state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? track))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(trimmedQuery) &&
                    !track.CleanTitle.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase) &&
                    !track.RawTitle.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase) &&
                    !track.ArtistName.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches.Add(new PlaylistTrackOptionDto(
                    track.TrackId,
                    track.CleanTitle,
                    track.ArtistName,
                    track.AlbumArtUrl,
                    AlreadyQueuedInRound: false));
            }

            return matches
                .OrderBy(t => t.CleanTitle, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.ArtistName, StringComparer.OrdinalIgnoreCase)
                .Take(clampedLimit)
                .ToArray();
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<RoomQueueDto> ReorderRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedUpcomingTrackIds);
        RoomRuntimeState state = RequireRoom(roomCode);
        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            int lockedCount = GetLockedSlotCountUnderLock(state, plan);
            if (lockedCount >= plan.QueuedTrackIds.Count)
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} has no editable upcoming songs.");
            }

            List<Guid> currentUpcoming = plan.QueuedTrackIds.GetRange(lockedCount, plan.QueuedTrackIds.Count - lockedCount);
            if (!IsExactMultisetPermutation(currentUpcoming, orderedUpcomingTrackIds))
            {
                throw new InvalidOperationException(
                    $"Reordering is strictly within Round {gameRoundNumber}'s unlocked upcoming songs.");
            }

            List<Guid> nextQueue = new(plan.QueuedTrackIds.Count);
            for (int i = 0; i < lockedCount; i++)
            {
                nextQueue.Add(plan.QueuedTrackIds[i]);
            }

            nextQueue.AddRange(orderedUpcomingTrackIds);
            plan.QueuedTrackIds = nextQueue;
            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);
        return updatedQueue;
    }

    public async Task<RoomQueueDto> ReplaceQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        bool needsMetadata;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            ValidateTrackInRoundPool(plan, replacementTrackId);
            needsMetadata = !state.TrackMetadataById.ContainsKey(replacementTrackId);
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (needsMetadata)
        {
            await HydrateMissingTrackMetadataAsync(state, [replacementTrackId], cancellationToken);
        }

        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            ValidateTrackInRoundPool(plan, replacementTrackId);

            int lockedCount = GetLockedSlotCountUnderLock(state, plan);
            if (songNumber < 1 || songNumber > plan.QueuedTrackIds.Count)
            {
                throw new InvalidOperationException($"Song slot {songNumber} does not exist in Round {gameRoundNumber}.");
            }

            if (songNumber <= lockedCount)
            {
                throw new InvalidOperationException($"Song {songNumber} in Round {gameRoundNumber} is locked and cannot be replaced.");
            }

            for (int i = 0; i < plan.QueuedTrackIds.Count; i++)
            {
                if (i != songNumber - 1 && plan.QueuedTrackIds[i] == replacementTrackId)
                {
                    throw new InvalidOperationException($"That song is already queued in Round {gameRoundNumber}.");
                }
            }

            plan.QueuedTrackIds[songNumber - 1] = replacementTrackId;
            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);
        return updatedQueue;
    }

    public async Task<RoomQueueDto> AddTrackToRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        bool needsMetadata;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            ValidateTrackInRoundPool(plan, trackId);
            needsMetadata = !state.TrackMetadataById.ContainsKey(trackId);
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (needsMetadata)
        {
            await HydrateMissingTrackMetadataAsync(state, [trackId], cancellationToken);
        }

        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;
        SongContextDto? updatedSongContext = null;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            ValidateTrackInRoundPool(plan, trackId);

            if (state.Status == RoomStatus.Finished ||
                plan.IsCompleted ||
                plan.GameRoundNumber < state.CurrentGameRoundNumber ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} is already completed and cannot accept new songs.");
            }

            if (plan.QueuedTrackIds.Count >= GameGroupNames.MaxSongsPerRound ||
                plan.EffectiveSongsCount >= GameGroupNames.MaxSongsPerRound)
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} has reached the maximum of {GameGroupNames.MaxSongsPerRound} songs.");
            }

            if (plan.QueuedTrackIds.Contains(trackId))
            {
                throw new InvalidOperationException($"That song is already queued in Round {gameRoundNumber}.");
            }

            plan.QueuedTrackIds.Add(trackId);
            plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
            plan.ConfiguredSongsCount = Math.Max(plan.ConfiguredSongsCount, plan.EffectiveSongsCount);
            if (plan.PlaylistTrackIds is { Count: > 0 })
            {
                plan.IsCappedToPlaylist = plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;
            }

            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);

            if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentRound is not null)
            {
                updatedSongContext = new SongContextDto(
                    state.CurrentRound.RoundId,
                    state.CurrentGameRoundNumber,
                    state.TotalRounds,
                    state.CurrentSongNumber,
                    plan.EffectiveSongsCount,
                    plan.PlaylistName,
                    state.ScoringMode);
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);
        if (updatedSongContext is not null)
        {
            await RoomBroadcastClients(state.RoomCode).SongContextUpdated(updatedSongContext);
        }

        return updatedQueue;
    }

    public async Task<RoomQueueDto> RemoveQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;
        SongContextDto? updatedSongContext = null;
        SummaryDetailsDto? finalizedSummary = null;
        CompleteRoundPersistenceOptions? finalizedPersistence = null;
        Guid finalizedRoundId = Guid.Empty;
        bool finalizedGameEnded = false;
        int finalizedTotalRounds = 0;
        IReadOnlyList<PlayerSummaryDto>? finalizedTop15 = null;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);

            if (state.Status == RoomStatus.Finished ||
                plan.IsCompleted ||
                plan.GameRoundNumber < state.CurrentGameRoundNumber ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} is already completed and cannot be modified.");
            }

            if (plan.QueuedTrackIds.Count <= 1)
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} must keep at least 1 song.");
            }

            if (songNumber < 1 || songNumber > plan.QueuedTrackIds.Count)
            {
                throw new InvalidOperationException($"Song slot {songNumber} does not exist in Round {gameRoundNumber}.");
            }

            int lockedCount = GetLockedSlotCountUnderLock(state, plan);
            if (songNumber <= lockedCount)
            {
                throw new InvalidOperationException($"Song {songNumber} in Round {gameRoundNumber} is locked and cannot be removed.");
            }

            plan.QueuedTrackIds.RemoveAt(songNumber - 1);
            plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
            plan.ConfiguredSongsCount = plan.EffectiveSongsCount;
            plan.IsCappedToPlaylist = plan.PlaylistTrackIds is { Count: > 0 } &&
                plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;

            if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentRound is not null)
            {
                updatedSongContext = new SongContextDto(
                    state.CurrentRound.RoundId,
                    state.CurrentGameRoundNumber,
                    state.TotalRounds,
                    state.CurrentSongNumber,
                    plan.EffectiveSongsCount,
                    plan.PlaylistName,
                    state.ScoringMode);

                // If currently in SongSummary and removing the last upcoming song completes the round,
                // finalize round scores immediately so RoundSummary / GameEnded stays mathematically consistent.
                if (state.Status == RoomStatus.SongSummary &&
                    state.CurrentSongNumber >= plan.EffectiveSongsCount)
                {
                    plan.IsCompleted = true;
                    bool isFinalRound = state.CurrentGameRoundNumber >= state.TotalRounds;
                    SummaryKind summaryKind = isFinalRound ? SummaryKind.Game : SummaryKind.Round;
                    RoomStatus nextStatus = isFinalRound ? RoomStatus.Finished : RoomStatus.RoundSummary;
                    IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = FinalizeRoundScoresUnderLock(
                        state,
                        state.CurrentGameRoundNumber,
                        markCompleted: true);

                    state.Status = nextStatus;
                    state.RoundSummaryEnteredAtUtc = isFinalRound ? null : now;
                    state.ScoreboardRevealCompleted = false;
                    state.ScoreboardRevealCompletedAtUtc = null;
                    (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, nextStatus, state.CurrentRound);
                    state.LastSummaryDetails = summary;

                    finalizedSummary = summary;
                    finalizedRoundId = state.CurrentRound.RoundId;
                    finalizedGameEnded = isFinalRound;
                    finalizedTotalRounds = state.TotalRounds;
                    finalizedTop15 = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
                    finalizedPersistence = new CompleteRoundPersistenceOptions(
                        nextStatus,
                        state.CurrentGameRoundNumber,
                        state.CurrentSongNumber,
                        PersistRoundSummaryScores: true,
                        PlayerScores: snapshots);
                }
            }

            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        if (finalizedPersistence is not null && finalizedRoundId != Guid.Empty)
        {
            await _roundStore.CompleteRoundAsync(state.RoomCode, finalizedRoundId, now, finalizedPersistence, cancellationToken);
        }

        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);

        IGameClient clients = RoomBroadcastClients(state.RoomCode);
        if (updatedSongContext is not null)
        {
            await clients.SongContextUpdated(updatedSongContext);
        }

        if (finalizedSummary is not null)
        {
            await clients.StageSummaryUpdated(finalizedSummary);
            if (finalizedGameEnded && finalizedTop15 is not null)
            {
                await clients.GameEnded(finalizedTotalRounds, finalizedTop15);
            }
        }

        return updatedQueue;
    }

    public async Task<RoomQueueDto> SetRoundSongCountAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<Guid> missingPoolMetadata = [];

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            if (plan.PlaylistTrackIds is { Count: > 0 })
            {
                foreach (Guid id in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(id))
                    {
                        missingPoolMetadata.Add(id);
                    }
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (missingPoolMetadata.Count > 0)
        {
            await HydrateMissingTrackMetadataAsync(state, missingPoolMetadata, cancellationToken);
        }

        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;
        SongContextDto? updatedSongContext = null;
        SummaryDetailsDto? finalizedSummary = null;
        CompleteRoundPersistenceOptions? finalizedPersistence = null;
        Guid finalizedRoundId = Guid.Empty;
        bool finalizedGameEnded = false;
        int finalizedTotalRounds = 0;
        IReadOnlyList<PlayerSummaryDto>? finalizedTop15 = null;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);

            if (state.Status == RoomStatus.Finished ||
                plan.IsCompleted ||
                plan.GameRoundNumber < state.CurrentGameRoundNumber ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} is already completed and cannot be modified.");
            }

            int lockedCount = GetLockedSlotCountUnderLock(state, plan);
            int minAllowed = Math.Max(1, lockedCount);
            int distinctPoolCount = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Count()
                : plan.QueuedTrackIds.Count;
            int maxAllowed = Math.Clamp(Math.Max(minAllowed, distinctPoolCount), minAllowed, GameGroupNames.MaxSongsPerRound);

            if (targetSongCount < minAllowed || targetSongCount > maxAllowed)
            {
                throw new InvalidOperationException(
                    $"Round {gameRoundNumber} song count must be between {minAllowed} and {maxAllowed}.");
            }

            if (targetSongCount > plan.QueuedTrackIds.Count)
            {
                int needed = targetSongCount - plan.QueuedTrackIds.Count;
                HashSet<Guid> alreadyInRound = [.. plan.QueuedTrackIds];
                List<Guid> unusedPool = plan.PlaylistTrackIds is { Count: > 0 }
                    ? plan.PlaylistTrackIds.Distinct().Where(id => !alreadyInRound.Contains(id)).ToList()
                    : [];

                if (unusedPool.Count < needed)
                {
                    throw new InvalidOperationException(
                        $"Only {unusedPool.Count} unused song(s) remain in Round {gameRoundNumber}'s playlist.");
                }

                HashSet<Guid> usedInOtherRounds = [];
                foreach (RoomRoundPlanState other in state.RoundPlans)
                {
                    if (other.GameRoundNumber != gameRoundNumber)
                    {
                        foreach (Guid id in other.QueuedTrackIds)
                        {
                            usedInOtherRounds.Add(id);
                        }
                    }
                }

                List<Guid> added = RoomQueuePlanner.MaterializeRoundQueue(unusedPool, needed, usedInOtherRounds);
                plan.QueuedTrackIds.AddRange(added);
            }
            else if (targetSongCount < plan.QueuedTrackIds.Count)
            {
                // Shrink from the bottom, keeping locked and earlier upcoming slots intact
                plan.QueuedTrackIds.RemoveRange(targetSongCount, plan.QueuedTrackIds.Count - targetSongCount);
            }

            plan.EffectiveSongsCount = plan.QueuedTrackIds.Count;
            plan.ConfiguredSongsCount = plan.EffectiveSongsCount;
            plan.IsCappedToPlaylist = plan.PlaylistTrackIds is { Count: > 0 } &&
                plan.PlaylistTrackIds.Count < plan.ConfiguredSongsCount;

            if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentRound is not null)
            {
                updatedSongContext = new SongContextDto(
                    state.CurrentRound.RoundId,
                    state.CurrentGameRoundNumber,
                    state.TotalRounds,
                    state.CurrentSongNumber,
                    plan.EffectiveSongsCount,
                    plan.PlaylistName,
                    state.ScoringMode);

                if (state.Status == RoomStatus.SongSummary &&
                    state.CurrentSongNumber >= plan.EffectiveSongsCount)
                {
                    plan.IsCompleted = true;
                    bool isFinalRound = state.CurrentGameRoundNumber >= state.TotalRounds;
                    SummaryKind summaryKind = isFinalRound ? SummaryKind.Game : SummaryKind.Round;
                    RoomStatus nextStatus = isFinalRound ? RoomStatus.Finished : RoomStatus.RoundSummary;
                    IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = FinalizeRoundScoresUnderLock(
                        state,
                        state.CurrentGameRoundNumber,
                        markCompleted: true);

                    state.Status = nextStatus;
                    state.RoundSummaryEnteredAtUtc = isFinalRound ? null : now;
                    state.ScoreboardRevealCompleted = false;
                    state.ScoreboardRevealCompletedAtUtc = null;
                    (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, nextStatus, state.CurrentRound);
                    state.LastSummaryDetails = summary;

                    finalizedSummary = summary;
                    finalizedRoundId = state.CurrentRound.RoundId;
                    finalizedGameEnded = isFinalRound;
                    finalizedTotalRounds = state.TotalRounds;
                    finalizedTop15 = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
                    finalizedPersistence = new CompleteRoundPersistenceOptions(
                        nextStatus,
                        state.CurrentGameRoundNumber,
                        state.CurrentSongNumber,
                        PersistRoundSummaryScores: true,
                        PlayerScores: snapshots);
                }
            }

            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        if (finalizedPersistence is not null && finalizedRoundId != Guid.Empty)
        {
            await _roundStore.CompleteRoundAsync(state.RoomCode, finalizedRoundId, now, finalizedPersistence, cancellationToken);
        }

        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);

        IGameClient clients = RoomBroadcastClients(state.RoomCode);
        if (updatedSongContext is not null)
        {
            await clients.SongContextUpdated(updatedSongContext);
        }

        if (finalizedSummary is not null)
        {
            await clients.StageSummaryUpdated(finalizedSummary);
            if (finalizedGameEnded && finalizedTop15 is not null)
            {
                await clients.GameEnded(finalizedTotalRounds, finalizedTop15);
            }
        }

        return updatedQueue;
    }

    public async Task<RoomQueueDto> ShuffleRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        List<Guid> missingPoolMetadata = [];

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
            if (plan.PlaylistTrackIds is { Count: > 0 })
            {
                foreach (Guid id in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(id))
                    {
                        missingPoolMetadata.Add(id);
                    }
                }
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        if (missingPoolMetadata.Count > 0)
        {
            await HydrateMissingTrackMetadataAsync(state, missingPoolMetadata, cancellationToken);
        }

        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);

            if (state.Status == RoomStatus.Finished ||
                plan.IsCompleted ||
                plan.GameRoundNumber < state.CurrentGameRoundNumber ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} is already completed and cannot be shuffled.");
            }

            int lockedCount = GetLockedSlotCountUnderLock(state, plan);
            int upcomingCount = plan.QueuedTrackIds.Count - lockedCount;
            if (upcomingCount <= 0)
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} has no upcoming songs to shuffle.");
            }

            HashSet<Guid> lockedSet = [];
            List<Guid> lockedPrefix = new(lockedCount);
            for (int i = 0; i < lockedCount; i++)
            {
                lockedPrefix.Add(plan.QueuedTrackIds[i]);
                lockedSet.Add(plan.QueuedTrackIds[i]);
            }

            List<Guid> previousUpcoming = plan.QueuedTrackIds.GetRange(lockedCount, upcomingCount);
            List<Guid> eligiblePool = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Where(id => !lockedSet.Contains(id)).ToList()
                : [.. previousUpcoming];

            if (eligiblePool.Count == 0)
            {
                throw new InvalidOperationException($"Round {gameRoundNumber} has no available tracks to shuffle.");
            }

            // Prefer brand-new tracks not in the previous upcoming slice or other rounds, then fill from remaining pool.
            HashSet<Guid> preferAvoid = [.. previousUpcoming];
            foreach (RoomRoundPlanState other in state.RoundPlans)
            {
                if (other.GameRoundNumber != gameRoundNumber)
                {
                    foreach (Guid id in other.QueuedTrackIds)
                    {
                        preferAvoid.Add(id);
                    }
                }
            }

            List<Guid> regenerated = RoomQueuePlanner.MaterializeRoundQueue(eligiblePool, upcomingCount, preferAvoid);
            if (regenerated.Count == previousUpcoming.Count &&
                regenerated.Count > 1 &&
                regenerated.SequenceEqual(previousUpcoming))
            {
                // Guarantee visible change when shuffling the exact same multiset of >1 upcoming tracks
                (regenerated[0], regenerated[^1]) = (regenerated[^1], regenerated[0]);
            }

            List<Guid> nextQueue = new(lockedCount + regenerated.Count);
            nextQueue.AddRange(lockedPrefix);
            nextQueue.AddRange(regenerated);
            plan.QueuedTrackIds = nextQueue;

            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);
        return updatedQueue;
    }

    public async Task<RoomQueueDto> UpdateRoundPlaylistAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string providerType,
        string? externalPlaylistId,
        string? playlistName,
        CancellationToken cancellationToken = default)
    {
        if (_providerRegistry is null)
        {
            throw new InvalidOperationException("Music provider registry is not available for playlist switching.");
        }

        RoomRuntimeState state = RequireRoom(roomCode);
        string normalizedProvider = _providerRegistry.NormalizeProviderType(providerType);
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        string? normalizedPlaylistName = string.IsNullOrWhiteSpace(playlistName)
            ? (string.Equals(normalizedProvider, "local", StringComparison.OrdinalIgnoreCase) ? "Built-in Demo Pack" : null)
            : playlistName.Trim();

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            EnsureRoundUnstartedUnderLock(state, gameRoundNumber);
        }
        finally
        {
            state.SyncLock.Release();
        }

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

        Guid[] distinctIds = resolvedList.Select(t => t.TrackId).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            throw new InvalidOperationException($"No playable tracks were found for Round {gameRoundNumber}'s selected playlist.");
        }

        RoomRoundPlanSpec updatedSpec;
        RoomQueueDto updatedQueue;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomRoundPlanState plan = EnsureRoundUnstartedUnderLock(state, gameRoundNumber);

            foreach (ResolvedMusicTrack resolved in resolvedList)
            {
                state.TrackMetadataById[resolved.TrackId] = resolved.ToSelectedTrack();
            }

            HashSet<Guid> usedInOtherRounds = [];
            foreach (RoomRoundPlanState other in state.RoundPlans)
            {
                if (other.GameRoundNumber != gameRoundNumber)
                {
                    foreach (Guid id in other.QueuedTrackIds)
                    {
                        usedInOtherRounds.Add(id);
                    }
                }
            }

            int configuredSongs = Math.Clamp(plan.ConfiguredSongsCount, 1, GameGroupNames.MaxSongsPerRound);
            int effectiveSongs = Math.Min(configuredSongs, distinctIds.Length);
            bool isCapped = distinctIds.Length < configuredSongs;
            List<Guid> nextQueue = RoomQueuePlanner.MaterializeRoundQueue(distinctIds, effectiveSongs, usedInOtherRounds);

            plan.ProviderType = normalizedProvider;
            plan.ExternalPlaylistId = normalizedPlaylistId;
            plan.PlaylistName = normalizedPlaylistName;
            plan.PlaylistTrackIds = distinctIds;
            plan.EffectiveSongsCount = nextQueue.Count;
            plan.IsCappedToPlaylist = isCapped;
            plan.QueuedTrackIds = nextQueue;

            updatedSpec = plan.ToSpec();
            updatedQueue = BuildRoomQueueUnderLock(state);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roundStore.UpdateRoundPlanConfigAsync(state.RoomCode, updatedSpec, cancellationToken);
        await _hubContext.Clients.Group(GameGroupNames.HostGroup(state.RoomCode)).RoomQueueUpdated(updatedQueue);
        return updatedQueue;
    }

    public async Task<ModerationRosterPageDto> GetModerationRosterAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);
        string trimmedSearch = search?.Trim() ?? string.Empty;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);

            IEnumerable<RoomPlayerState> filtered = state.PlayersBySessionId.Values;
            if (!string.IsNullOrEmpty(trimmedSearch))
            {
                filtered = filtered.Where(p =>
                    p.DisplayName.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase));
            }

            List<RoomPlayerState> sorted = filtered
                .OrderByDescending(p => p.TotalScore)
                .ThenByDescending(p => p.CurrentRoundScore)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.LastSeenUtc)
                .ToList();

            int totalCount = sorted.Count;
            int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
            int clampedPage = Math.Clamp(page, 1, totalPages);
            int skip = (clampedPage - 1) * clampedPageSize;

            ModerationPlayerDto[] pageItems = sorted
                .Skip(skip)
                .Take(clampedPageSize)
                .Select(p => BuildModerationPlayerDtoUnderLock(state, p))
                .ToArray();

            return new ModerationRosterPageDto(
                state.RoomCode,
                state.CurrentGameRoundNumber,
                state.ScoringMode,
                totalCount,
                clampedPage,
                clampedPageSize,
                totalPages,
                pageItems);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    public async Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (deltaPoints == 0)
        {
            throw new ArgumentException("Score adjustment delta must be non-zero.", nameof(deltaPoints));
        }

        if (deltaPoints is < -100_000 or > 100_000)
        {
            throw new ArgumentException("Score adjustment delta must be between -100,000 and +100,000.", nameof(deltaPoints));
        }

        RoomRuntimeState state = RequireRoom(roomCode);
        string? normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (normalizedReason is { Length: > 200 })
        {
            normalizedReason = normalizedReason[..200];
        }

        ModerationPlayerDto updatedPlayerDto;
        ScoreAdjustmentPersistenceRequest persistenceRequest;
        SummaryDetailsDto? updatedSummary = null;
        IReadOnlyList<PlayerSummaryDto> topPlayers;
        int activePlayerCount;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomPlayerState? target = state.FindPlayerByPublicId(playerId);
            if (target is null)
            {
                throw new InvalidOperationException("Player was not found in this room.");
            }

            if (state.CurrentGameRoundNumber <= 0 ||
                gameRoundNumber < 1 ||
                gameRoundNumber > state.CurrentGameRoundNumber)
            {
                throw new InvalidOperationException(
                    $"Score adjustments are only allowed for started or current rounds (1..{Math.Max(1, state.CurrentGameRoundNumber)}).");
            }

            bool isActiveRound = gameRoundNumber == state.CurrentGameRoundNumber;
            bool isCompletedRound = gameRoundNumber < state.CurrentGameRoundNumber ||
                state.Status is RoomStatus.RoundSummary or RoomStatus.Finished;

            int previousRoundScore = isActiveRound
                ? target.CurrentRoundScore
                : target.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
            int nextRoundScore = Math.Max(0, previousRoundScore + deltaPoints);

            if (isActiveRound)
            {
                target.CurrentRoundScore = nextRoundScore;
            }

            bool persistRoundSummaryScores = isCompletedRound || state.ScoringMode == ScoringMode.Absolute;
            if (persistRoundSummaryScores)
            {
                target.RoundScoresByRound[gameRoundNumber] = nextRoundScore;
                state.RecomputeAllGameScores();
            }

            if (state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
            {
                SummaryKind summaryKind = state.Status switch
                {
                    RoomStatus.SongSummary => SummaryKind.Song,
                    RoomStatus.RoundSummary => SummaryKind.Round,
                    _ => SummaryKind.Game
                };
                (SummaryDetailsDto preview, _) = state.BuildDualScoreboards(summaryKind, state.Status, state.CurrentRound);
                state.LastSummaryDetails = preview;
                updatedSummary = preview;
            }

            topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
            activePlayerCount = state.ActiveConnectedPlayerCount;
            updatedPlayerDto = BuildModerationPlayerDtoUnderLock(state, target);

            IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = BuildPlayerScoreSnapshotsUnderLock(state, gameRoundNumber);
            persistenceRequest = new ScoreAdjustmentPersistenceRequest(
                state.RoomCode,
                target.PlayerSessionId,
                target.PublicPlayerId,
                gameRoundNumber,
                deltaPoints,
                nextRoundScore,
                normalizedReason,
                hostUserId,
                UpdateActiveRoundScore: isActiveRound,
                PersistRoundSummaryScores: persistRoundSummaryScores,
                AllPlayerScores: snapshots);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _moderation.PersistScoreAdjustmentAsync(persistenceRequest, cancellationToken);
        await HostAndDisplayClients(state.RoomCode).RoomRosterUpdated(activePlayerCount, topPlayers);
        await RoomBroadcastClients(state.RoomCode).StandingsUpdated(updatedSummary, topPlayers);

        return updatedPlayerDto;
    }

    public async Task KickPlayerAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        string? normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (normalizedReason is { Length: > 200 })
        {
            normalizedReason = normalizedReason[..200];
        }

        string targetSid;
        Guid? targetUserId;
        string[] evictedConnectionIds;
        KickPlayerPersistenceRequest persistenceRequest;
        SummaryDetailsDto? updatedSummary = null;
        IReadOnlyList<PlayerSummaryDto> topPlayers;
        int activePlayerCount;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            RoomPlayerState? target = state.FindPlayerByPublicId(playerId);
            if (target is null)
            {
                throw new InvalidOperationException("Player was not found in this room.");
            }

            targetSid = target.PlayerSessionId;
            targetUserId = target.UserId;
            string targetDisplayName = target.DisplayName;
            evictedConnectionIds = target.ConnectionIds.ToArray();

            state.KickedSessionIds.Add(targetSid);
            if (targetUserId.HasValue)
            {
                state.KickedUserIds.Add(targetUserId.Value);
            }

            state.PlayersBySessionId.Remove(targetSid);
            state.SolvedTitlePlayers.Remove(targetSid);
            state.SolvedArtistPlayers.Remove(targetSid);
            state.WrongGuessLastAttemptUtc.Remove(targetSid);

            foreach (string connId in evictedConnectionIds)
            {
                _connections.TryRemove(connId, out _);
            }

            state.RecomputeAllGameScores();

            if (state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
            {
                SummaryKind summaryKind = state.Status switch
                {
                    RoomStatus.SongSummary => SummaryKind.Song,
                    RoomStatus.RoundSummary => SummaryKind.Round,
                    _ => SummaryKind.Game
                };
                (SummaryDetailsDto preview, _) = state.BuildDualScoreboards(summaryKind, state.Status, state.CurrentRound);
                state.LastSummaryDetails = preview;
                updatedSummary = preview;
            }

            topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
            activePlayerCount = state.ActiveConnectedPlayerCount;

            HashSet<int> completedRounds = [];
            foreach (RoomPlayerState remaining in state.PlayersBySessionId.Values)
            {
                foreach (int r in remaining.RoundScoresByRound.Keys)
                {
                    completedRounds.Add(r);
                }
            }

            List<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> remainingRoundSnapshots = [];
            foreach (int r in completedRounds.OrderBy(x => x))
            {
                foreach (PlayerScoreSnapshotRecord snap in BuildPlayerScoreSnapshotsUnderLock(state, r))
                {
                    remainingRoundSnapshots.Add((r, snap));
                }
            }

            (string PlayerSessionId, int TotalScore)[] remainingTotals = state.PlayersBySessionId.Values
                .Select(p => (p.PlayerSessionId, p.TotalScore))
                .ToArray();

            persistenceRequest = new KickPlayerPersistenceRequest(
                state.RoomCode,
                targetSid,
                target.PublicPlayerId,
                targetUserId,
                targetDisplayName,
                hostUserId,
                normalizedReason,
                completedRounds.OrderBy(x => x).ToArray(),
                remainingRoundSnapshots,
                remainingTotals);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _moderation.PersistPlayerKickAsync(persistenceRequest, cancellationToken);

        foreach (string connId in evictedConnectionIds)
        {
            await _hubContext.Clients.Client(connId).KickedFromRoom(state.RoomCode, "Removed from room");
            await _hubContext.Groups.RemoveFromGroupAsync(
                connId,
                GameGroupNames.PlayersGroup(state.RoomCode),
                cancellationToken);
        }

        await HostAndDisplayClients(state.RoomCode).RoomRosterUpdated(activePlayerCount, topPlayers);
        await RoomBroadcastClients(state.RoomCode).StandingsUpdated(updatedSummary, topPlayers);
    }

    private static ModerationPlayerDto BuildModerationPlayerDtoUnderLock(
        RoomRuntimeState state,
        RoomPlayerState player)
    {
        Dictionary<int, int> roundScores = new();
        foreach ((int roundNum, int score) in player.RoundScoresByRound)
        {
            roundScores[roundNum] = score;
        }

        if (state.CurrentGameRoundNumber > 0)
        {
            roundScores[state.CurrentGameRoundNumber] = player.CurrentRoundScore;
        }

        return new ModerationPlayerDto(
            player.PublicPlayerId,
            player.DisplayName,
            player.IsRegistered,
            player.IsConnected,
            player.CurrentSongScore,
            player.CurrentRoundScore,
            player.TotalScore,
            state.SolvedTitlePlayers.ContainsKey(player.PlayerSessionId),
            state.SolvedArtistPlayers.ContainsKey(player.PlayerSessionId),
            roundScores);
    }

    private async Task HydrateMissingTrackMetadataAsync(
        RoomRuntimeState state,
        IReadOnlyCollection<Guid> missingIds,
        CancellationToken cancellationToken)
    {
        if (missingIds.Count == 0)
        {
            return;
        }

        IReadOnlyList<SelectedTrack> fetched = await _roundStore.GetTracksByIdsAsync(missingIds, cancellationToken);
        if (fetched.Count == 0)
        {
            return;
        }

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            foreach (SelectedTrack track in fetched)
            {
                state.TrackMetadataById[track.TrackId] = track;
            }
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    private static void CollectMissingTrackIdsUnderLock(
        RoomRuntimeState state,
        List<Guid> missingIds,
        bool includePools)
    {
        HashSet<Guid> seen = [];
        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            foreach (Guid id in plan.QueuedTrackIds)
            {
                if (!state.TrackMetadataById.ContainsKey(id) && seen.Add(id))
                {
                    missingIds.Add(id);
                }
            }

            if (includePools && plan.PlaylistTrackIds is { Count: > 0 })
            {
                foreach (Guid id in plan.PlaylistTrackIds)
                {
                    if (!state.TrackMetadataById.ContainsKey(id) && seen.Add(id))
                    {
                        missingIds.Add(id);
                    }
                }
            }
        }
    }

    private static RoomRoundPlanState RequireRoundPlanUnderLock(RoomRuntimeState state, int gameRoundNumber)
    {
        RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
        if (plan is null)
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} configuration was not found.");
        }

        return plan;
    }

    private static RoomRoundPlanState EnsureRoundUnstartedUnderLock(RoomRuntimeState state, int gameRoundNumber)
    {
        RoomRoundPlanState plan = RequireRoundPlanUnderLock(state, gameRoundNumber);
        if (state.Status == RoomStatus.Finished ||
            plan.IsCompleted ||
            plan.PlayedSongsCount > 0 ||
            (state.CurrentGameRoundNumber > 0 && plan.GameRoundNumber <= state.CurrentGameRoundNumber))
        {
            throw new InvalidOperationException($"Round {gameRoundNumber} has already started and its playlist can no longer be changed.");
        }

        return plan;
    }

    private static void ValidateTrackInRoundPool(RoomRoundPlanState plan, Guid trackId)
    {
        if (plan.PlaylistTrackIds is not { Count: > 0 } || !plan.PlaylistTrackIds.Contains(trackId))
        {
            throw new InvalidOperationException(
                $"Track is not part of Round {plan.GameRoundNumber}'s assigned playlist.");
        }
    }

    private static int GetLockedSlotCountUnderLock(RoomRuntimeState state, RoomRoundPlanState plan)
    {
        if (state.Status == RoomStatus.Finished ||
            plan.IsCompleted ||
            plan.GameRoundNumber < state.CurrentGameRoundNumber)
        {
            return plan.QueuedTrackIds.Count;
        }

        if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentGameRoundNumber > 0)
        {
            int locked = Math.Max(state.CurrentSongNumber, plan.PlayedSongsCount);
            return Math.Clamp(locked, 0, plan.QueuedTrackIds.Count);
        }

        return 0;
    }

    private static bool IsExactMultisetPermutation(IReadOnlyList<Guid> expected, IReadOnlyList<Guid> actual)
    {
        if (expected.Count != actual.Count)
        {
            return false;
        }

        Dictionary<Guid, int> counts = new(expected.Count);
        foreach (Guid id in expected)
        {
            counts[id] = counts.TryGetValue(id, out int existing) ? existing + 1 : 1;
        }

        foreach (Guid id in actual)
        {
            if (!counts.TryGetValue(id, out int remaining) || remaining <= 0)
            {
                return false;
            }

            counts[id] = remaining - 1;
        }

        return true;
    }

    private static RoomQueueDto BuildRoomQueueUnderLock(RoomRuntimeState state)
    {
        List<RoundQueueGroupDto> rounds = new(state.RoundPlans.Count);
        foreach (RoomRoundPlanState plan in state.RoundPlans.OrderBy(p => p.GameRoundNumber))
        {
            bool isStarted = state.CurrentGameRoundNumber > 0 &&
                (plan.GameRoundNumber <= state.CurrentGameRoundNumber || plan.PlayedSongsCount > 0 || plan.IsCompleted);
            bool isCompleted = plan.IsCompleted ||
                state.Status == RoomStatus.Finished ||
                (state.CurrentGameRoundNumber > 0 && plan.GameRoundNumber < state.CurrentGameRoundNumber) ||
                (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.Status == RoomStatus.RoundSummary);

            List<QueuedSongSlotDto> slots = new(plan.QueuedTrackIds.Count);
            for (int idx = 0; idx < plan.QueuedTrackIds.Count; idx++)
            {
                int songNum = idx + 1;
                Guid trackId = plan.QueuedTrackIds[idx];
                state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? meta);

                string slotStatus;
                if (isCompleted)
                {
                    slotStatus = "played";
                }
                else if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentGameRoundNumber > 0)
                {
                    if (songNum < state.CurrentSongNumber)
                    {
                        slotStatus = "played";
                    }
                    else if (songNum == state.CurrentSongNumber)
                    {
                        slotStatus = state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused
                            ? "playing"
                            : "played";
                    }
                    else
                    {
                        slotStatus = "upcoming";
                    }
                }
                else
                {
                    slotStatus = "upcoming";
                }

                slots.Add(new QueuedSongSlotDto(
                    songNum,
                    trackId,
                    meta?.CleanTitle ?? $"Track {songNum}",
                    meta?.ArtistName ?? "Unknown Artist",
                    meta?.AlbumArtUrl,
                    slotStatus));
            }

            HashSet<Guid> queuedSet = [.. plan.QueuedTrackIds];
            int remainingPoolTracksCount = plan.PlaylistTrackIds is { Count: > 0 }
                ? plan.PlaylistTrackIds.Distinct().Count(id => !queuedSet.Contains(id))
                : 0;

            rounds.Add(new RoundQueueGroupDto(
                plan.GameRoundNumber,
                plan.ProviderType,
                plan.ExternalPlaylistId,
                plan.PlaylistName,
                plan.ConfiguredSongsCount,
                plan.EffectiveSongsCount,
                plan.IsCappedToPlaylist,
                isStarted,
                isCompleted,
                slots,
                remainingPoolTracksCount));
        }

        return new RoomQueueDto(
            state.RoomCode,
            state.CurrentGameRoundNumber,
            state.CurrentSongNumber,
            rounds);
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
        SongContextDto songContext;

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

            int activeGameRound = Math.Max(1, state.CurrentGameRoundNumber);
            songContext = new SongContextDto(
                roundId,
                activeGameRound,
                totalRounds,
                Math.Max(1, state.CurrentSongNumber),
                state.GetEffectiveSongsInRound(activeGameRound),
                state.GetRoundPlan(activeGameRound)?.PlaylistName,
                state.ScoringMode);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _playbackState.MarkPlaybackStartedAsync(state.RoomCode, roundId, now, cancellationToken);

        IGameClient clients = RoomBroadcastClients(state.RoomCode);
        await clients.RoundStarted(roundId, roundNumber, totalRounds, initialTitleMask, initialArtistMask, durationMs);
        await clients.SongContextUpdated(songContext);
    }

    public async Task PausePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int elapsedMs;
        int lastKnownOffsetMs;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            if (state.Status != RoomStatus.Playing || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
            {
                throw new InvalidOperationException("Round is not currently playing.");
            }

            elapsedMs = state.ComputeEffectiveElapsedMs(now);
            state.Status = RoomStatus.Paused;
            state.PausedAtUtc = now;
            state.LastKnownAudioOffsetMs = elapsedMs;
            lastKnownOffsetMs = elapsedMs;
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _playbackState.MarkRoundPausedAsync(
            state.RoomCode,
            roundId,
            now,
            lastKnownOffsetMs,
            cancellationToken);

        await RoomBroadcastClients(state.RoomCode).RoundPaused(roundId, elapsedMs);
    }

    public async Task SkipCurrentSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        EndRoundTickAction endAction;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            VerifyHostCredentials(state, hostUserId, hostToken);
            if (state.Status is not (RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused) ||
                state.CurrentRound is null ||
                state.CurrentRound.RoundId != roundId)
            {
                throw new InvalidOperationException("No matching active song is in progress to skip.");
            }

            if (state.RoundEndDispatched)
            {
                throw new InvalidOperationException("Song completion is already in progress.");
            }

            endAction = TransitionToRoundSummaryUnderLock(state, state.CurrentRound, now);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await DispatchEndRoundTickAsync(state.RoomCode, now, endAction, cancellationToken);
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
            await _playbackState.UpdatePlaybackOffsetAsync(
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

        await _playbackState.MarkRoundResumedAsync(
            state.RoomCode,
            roundId,
            pausedDurationMs,
            lastKnownAudioOffsetMs,
            cancellationToken);

        if (driftAdjusted)
        {
            await _playbackState.UpdatePlaybackOffsetAsync(
                state.RoomCode,
                roundId,
                driftAdjustmentMs,
                lastKnownAudioOffsetMs,
                cancellationToken);
        }

        await RoomBroadcastClients(state.RoomCode)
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
        SummaryDetailsDto summaryDetails;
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

            if (state.Status is not (RoomStatus.SongSummary or RoomStatus.RoundSummary))
            {
                throw new InvalidOperationException($"Cannot finish game while room status is {state.Status}.");
            }

            if (state.CurrentGameRoundNumber > 0)
            {
                FinalizeRoundScoresUnderLock(state, state.CurrentGameRoundNumber, markCompleted: true);
            }

            state.Status = RoomStatus.Finished;
            state.RoundSummaryEnteredAtUtc = null;
            state.ScoreboardRevealCompleted = false;
            state.ScoreboardRevealCompletedAtUtc = null;
            state.IsAutoAdvancing = false;
            totalRounds = state.TotalRounds;

            (summaryDetails, _) = state.BuildDualScoreboards(SummaryKind.Game, RoomStatus.Finished, state.CurrentRound);
            state.LastSummaryDetails = summaryDetails;
            finalLeaderboard = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
        }
        finally
        {
            state.SyncLock.Release();
        }

        await _roomLifecycle.FinishRoomAsync(state.RoomCode, cancellationToken);

        IGameClient clients = RoomBroadcastClients(state.RoomCode);
        await clients.StageSummaryUpdated(summaryDetails);
        await clients.GameEnded(totalRounds, finalLeaderboard);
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
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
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
        player.CurrentSongScore += pointsAwarded;
        player.LastSongPoints = player.CurrentSongScore;
        player.CurrentRoundScore += pointsAwarded;
        player.LastRoundPoints = player.CurrentSongScore;
        if (state.ScoringMode == ScoringMode.Absolute)
        {
            player.RoundScoresByRound[round.GameRoundNumber] = player.CurrentRoundScore;
            state.RecomputeAllGameScores();
        }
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
            if (binding.Role == ConnectionRole.Host)
            {
                state.HostConnectionIds.Remove(connectionId);
                if (state.HostConnectionIds.Count == 0 && state.Status == RoomStatus.Playing)
                {
                    state.HostDisconnectedAtUtc ??= _timeProvider.GetUtcNow();
                }
            }
            else if (binding.Role == ConnectionRole.Display)
            {
                state.DisplayConnectionIds.Remove(connectionId);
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
            await _playerPresence.UpdatePlayerConnectionAsync(
                binding.RoomCode,
                disconnectedPlayerSid,
                isConnected: false,
                cancellationToken);

            await HostAndDisplayClients(binding.RoomCode)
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
            bool isAutoSummary = !isPlaying &&
                state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary &&
                state.AutoAdvanceEnabled;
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
                    if (state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary)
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
        if (state.Status is not (RoomStatus.SongSummary or RoomStatus.RoundSummary) ||
            !state.AutoAdvanceEnabled ||
            state.IsStartingRound ||
            state.IsAutoAdvancing ||
            !state.RoundSummaryEnteredAtUtc.HasValue)
        {
            return new DeferSummaryAction();
        }

        if (state.ScoreboardRevealCompleted)
        {
            DateTimeOffset holdStartedAt = state.ScoreboardRevealCompletedAtUtc ?? state.RoundSummaryEnteredAtUtc.Value;
            if ((now - holdStartedAt).TotalMilliseconds < state.SummaryDurationMs)
            {
                return new DeferSummaryAction();
            }
        }
        else
        {
            int estimatedRevealHoldMs = ScoreCalculator.ComputeScoreboardRevealHoldMs(
                state.PlayersBySessionId.Count,
                state.ScoreboardRevealIntervalMs);
            // When a Stage display is connected, hold until the Stage reports reveal completion (with a safety cap
            // in case the display tab freezes). Without Stage connected, fall back to the estimated reveal + summary hold.
            int requiredHoldMs = state.DisplayConnectionIds.Count > 0
                ? Math.Max(60_000, estimatedRevealHoldMs * 2) + state.SummaryDurationMs
                : estimatedRevealHoldMs + state.SummaryDurationMs;

            if ((now - state.RoundSummaryEnteredAtUtc.Value).TotalMilliseconds < requiredHoldMs)
            {
                return new DeferSummaryAction();
            }
        }

        int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
        bool hasMoreSongsInRound = state.CurrentSongNumber < state.GetEffectiveSongsInRound(activeRound);
        bool shouldFinishGame = !hasMoreSongsInRound && activeRound >= state.TotalRounds;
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
            if (state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary)
            {
                activeRoomCodes.Add(state.RoomCode);
            }
        }

        if (activeRoomCodes.Count > 0)
        {
            await _roomLifecycle.UpdateHeartbeatsAsync(activeRoomCodes, _ownerInstanceId, cancellationToken);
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
        IReadOnlyList<RecoveredRoomRecord> claimed = await _roomRecovery.ClaimAbandonedActiveRoomsAsync(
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

        if (state.EndSongEarlyEnabled && !state.RoundEndDispatched && state.HaveAllActivePlayersSolved())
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
        state.PausedAtUtc = null;
        state.ScoreboardRevealCompleted = false;
        state.ScoreboardRevealCompletedAtUtc = null;
        state.IsAutoAdvancing = false;

        int activeRound = Math.Max(1, round.GameRoundNumber);
        int effectiveSongsInRound = state.GetEffectiveSongsInRound(activeRound);
        bool hasMoreSongsInRound = round.SongNumber < effectiveSongsInRound;
        bool hasMoreGameRounds = activeRound < state.TotalRounds;
        bool isGameFinished = !hasMoreSongsInRound && !hasMoreGameRounds;

        RoomRoundPlanState? plan = state.GetRoundPlan(activeRound);
        if (plan is not null)
        {
            plan.PlayedSongsCount = Math.Max(plan.PlayedSongsCount, round.SongNumber);
            if (!hasMoreSongsInRound)
            {
                plan.IsCompleted = true;
            }
        }

        SummaryKind summaryKind;
        RoomStatus nextStatus;
        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots;

        if (hasMoreSongsInRound)
        {
            summaryKind = SummaryKind.Song;
            nextStatus = RoomStatus.SongSummary;
            snapshots = BuildPlayerScoreSnapshotsUnderLock(state, activeRound);
        }
        else
        {
            summaryKind = isGameFinished ? SummaryKind.Game : SummaryKind.Round;
            nextStatus = isGameFinished ? RoomStatus.Finished : RoomStatus.RoundSummary;
            snapshots = FinalizeRoundScoresUnderLock(state, activeRound, markCompleted: true);
        }

        state.Status = nextStatus;
        state.RoundSummaryEnteredAtUtc = isGameFinished ? null : now;
        (SummaryDetailsDto summary, _) = state.BuildDualScoreboards(summaryKind, nextStatus, round);
        state.LastSummaryDetails = summary;
        IReadOnlyList<PlayerSummaryDto> legacyTop15 = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);

        return new EndRoundTickAction(
            round.RoundId,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            summary,
            isGameFinished,
            state.TotalRounds,
            snapshots,
            legacyTop15);
    }

    private static IReadOnlyList<PlayerScoreSnapshotRecord> FinalizeRoundScoresUnderLock(
        RoomRuntimeState state,
        int gameRoundNumber,
        bool markCompleted)
    {
        if (markCompleted)
        {
            RoomRoundPlanState? plan = state.GetRoundPlan(gameRoundNumber);
            if (plan is not null)
            {
                plan.IsCompleted = true;
            }
        }

        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            player.RoundScoresByRound[gameRoundNumber] = player.CurrentRoundScore;
        }

        state.RecomputeAllGameScores();
        return BuildPlayerScoreSnapshotsUnderLock(state, gameRoundNumber);
    }

    private static IReadOnlyList<PlayerScoreSnapshotRecord> BuildPlayerScoreSnapshotsUnderLock(
        RoomRuntimeState state,
        int gameRoundNumber)
    {
        if (state.PlayersBySessionId.Count == 0)
        {
            return [];
        }

        int maxRoundScore = 0;
        if (state.ScoringMode == ScoringMode.Relative)
        {
            foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
            {
                int roundScore = gameRoundNumber == state.CurrentGameRoundNumber
                    ? player.CurrentRoundScore
                    : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
                if (roundScore > maxRoundScore)
                {
                    maxRoundScore = roundScore;
                }
            }
        }

        List<PlayerScoreSnapshotRecord> snapshots = new(state.PlayersBySessionId.Count);
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            int roundScore = gameRoundNumber == state.CurrentGameRoundNumber
                ? player.CurrentRoundScore
                : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
            int gamePointsAwarded = state.ScoringMode == ScoringMode.Relative
                ? ScoreCalculator.CalculateRelativeGameScore(roundScore, maxRoundScore)
                : roundScore;
            snapshots.Add(new PlayerScoreSnapshotRecord(
                player.PlayerSessionId,
                player.CurrentSongScore,
                roundScore,
                player.CurrentSongScore,
                player.TotalScore,
                gamePointsAwarded));
        }

        return snapshots;
    }

    private async Task DispatchPauseTickAsync(
        string roomCode,
        DateTimeOffset now,
        PauseRoundTickAction pause,
        CancellationToken cancellationToken)
    {
        await _playbackState.MarkRoundPausedAsync(
            roomCode,
            pause.RoundId,
            now,
            pause.LastKnownOffsetMs,
            cancellationToken);

        await RoomBroadcastClients(roomCode)
            .RoundPaused(pause.RoundId, pause.ElapsedMs);
    }

    private async Task DispatchEndRoundTickAsync(
        string roomCode,
        DateTimeOffset now,
        EndRoundTickAction end,
        CancellationToken cancellationToken)
    {
        CompleteRoundPersistenceOptions persistenceOptions = new(
            end.Summary.Status,
            end.Summary.GameRoundNumber,
            end.Summary.SongNumber,
            PersistRoundSummaryScores: end.Summary.SummaryKind is SummaryKind.Round or SummaryKind.Game,
            PlayerScores: end.PlayerSnapshots);

        await _roundStore.CompleteRoundAsync(roomCode, end.RoundId, now, persistenceOptions, cancellationToken);

        IGameClient clients = RoomBroadcastClients(roomCode);
        IReadOnlyList<PlayerSummaryDto> broadcastTop15 = end.RoundLeaderboardTop15 ?? end.Summary.PrimaryTop;
        await clients.RoundEnded(end.RoundId, end.CleanTitle, end.ArtistName, end.AlbumArtUrl, broadcastTop15);
        await clients.StageSummaryUpdated(end.Summary);
        if (end.IsGameFinished)
        {
            await clients.GameEnded(end.TotalRounds, broadcastTop15);
        }

        if (_rooms.TryGetValue(roomCode, out RoomRuntimeState? state))
        {
            RoomQueueDto? updatedQueue = null;
            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (state.RoundPlans.Count > 0)
                {
                    updatedQueue = BuildRoomQueueUnderLock(state);
                }
            }
            finally
            {
                state.SyncLock.Release();
            }

            if (updatedQueue is not null)
            {
                await _hubContext.Clients.Group(GameGroupNames.HostGroup(roomCode)).RoomQueueUpdated(updatedQueue);
            }
        }
    }

    private async Task ReconstructRecoveredRoomAsync(
        RecoveredRoomRecord recovered,
        CancellationToken cancellationToken)
    {
        bool addedNew = false;
        RoomRuntimeState state = _rooms.GetOrAdd(recovered.RoomCode, _ =>
        {
            addedNew = true;
            RoomRuntimeState created = new(
                recovered.RoomCode,
                recovered.HostUserId,
                recovered.HostName,
                recovered.HostTokenHash,
                recovered.TotalRounds,
                recovered.SongsPerRound,
                recovered.ScoringMode)
            {
                ProviderType = recovered.ProviderType,
                ExternalPlaylistId = recovered.ExternalPlaylistId,
                PlaylistTrackIds = recovered.PlaylistTrackIds,
                DisplayTokenHash = recovered.DisplayTokenHash,
                EndSongEarlyEnabled = recovered.EndSongEarlyEnabled,
                AutoAdvanceEnabled = recovered.AutoAdvanceEnabled,
                SummaryDurationMs = recovered.SummaryDurationMs,
                ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs,
                Status = recovered.Status,
                CurrentRoundNumber = recovered.CurrentRoundNumber,
                CurrentGameRoundNumber = recovered.CurrentGameRoundNumber,
                CurrentSongNumber = recovered.CurrentSongNumber
            };
            HydrateRoundPlansUnderLock(created, recovered.RoundPlans);
            return created;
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
            state.DisplayTokenHash ??= recovered.DisplayTokenHash;
            state.SongsPerRound = Math.Max(1, recovered.SongsPerRound);
            state.ScoringMode = recovered.ScoringMode;
            state.EndSongEarlyEnabled = recovered.EndSongEarlyEnabled;
            state.AutoAdvanceEnabled = recovered.AutoAdvanceEnabled;
            state.SummaryDurationMs = recovered.SummaryDurationMs;
            state.ScoreboardRevealIntervalMs = recovered.ScoreboardRevealIntervalMs;
            state.ProviderType = string.IsNullOrWhiteSpace(recovered.ProviderType) ? state.ProviderType : recovered.ProviderType;
            state.ExternalPlaylistId ??= recovered.ExternalPlaylistId;
            state.PlaylistTrackIds ??= recovered.PlaylistTrackIds;
            state.Status = recovered.Status;
            state.CurrentRoundNumber = recovered.CurrentRoundNumber;
            state.CurrentGameRoundNumber = recovered.CurrentGameRoundNumber;
            state.CurrentSongNumber = recovered.CurrentSongNumber;
            HydrateRoundPlansUnderLock(state, recovered.RoundPlans);
            SyncRoundPlanProgressFromRecoveryUnderLock(state);

            foreach (RecoveredRoomPlayer p in recovered.Players)
            {
                if (state.PlayersBySessionId.TryGetValue(p.PlayerSessionId, out RoomPlayerState? existingPlayer))
                {
                    existingPlayer.UserId ??= p.UserId;
                    existingPlayer.TotalScore = Math.Max(existingPlayer.TotalScore, p.TotalScore);
                    existingPlayer.CurrentRoundScore = Math.Max(existingPlayer.CurrentRoundScore, p.CurrentRoundScore);
                    existingPlayer.CurrentSongScore = Math.Max(existingPlayer.CurrentSongScore, p.CurrentSongScore);
                    existingPlayer.LastSongPoints ??= p.LastSongPoints > 0 ? p.LastSongPoints : null;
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
                        CurrentRoundScore = p.CurrentRoundScore,
                        CurrentSongScore = p.CurrentSongScore,
                        LastSongPoints = p.LastSongPoints > 0 ? p.LastSongPoints : null,
                        LastRoundPoints = p.LastSongPoints > 0 ? p.LastSongPoints : null,
                        IsConnected = p.IsConnected,
                        LastSeenUtc = p.LastSeenUtc
                    };
                }
            }

            if (recovered.RoundPlayerScores is { Count: > 0 })
            {
                foreach (RecoveredRoundPlayerScore rs in recovered.RoundPlayerScores)
                {
                    if (state.PlayersBySessionId.TryGetValue(rs.PlayerSessionId, out RoomPlayerState? player))
                    {
                        player.RoundScoresByRound[rs.GameRoundNumber] = rs.RoundScore;
                    }
                }
            }

            if (recovered.KickedPlayers is { Count: > 0 })
            {
                foreach (RecoveredKickedPlayer kicked in recovered.KickedPlayers)
                {
                    state.KickedSessionIds.Add(kicked.PlayerSessionId);
                    if (kicked.UserId.HasValue)
                    {
                        state.KickedUserIds.Add(kicked.UserId.Value);
                    }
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

                int recoveredGameRound = round.GameRoundNumber > 0
                    ? round.GameRoundNumber
                    : (recovered.CurrentGameRoundNumber > 0 ? recovered.CurrentGameRoundNumber : round.RoundNumber);
                int recoveredSongNum = round.SongNumber > 0
                    ? round.SongNumber
                    : (recovered.CurrentSongNumber > 0 ? recovered.CurrentSongNumber : 1);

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
                    schedule,
                    recoveredGameRound,
                    recoveredSongNum);

                Dictionary<string, int> restoredRoundScores = state.PlayersBySessionId.ToDictionary(
                    kv => kv.Key,
                    kv => kv.Value.CurrentRoundScore,
                    StringComparer.Ordinal);
                Dictionary<string, int> restoredSongScores = state.PlayersBySessionId.ToDictionary(
                    kv => kv.Key,
                    kv => kv.Value.CurrentSongScore,
                    StringComparer.Ordinal);

                state.InitializeRoundState(roundConfig, recovered.Status);
                foreach ((string sid, int roundScore) in restoredRoundScores)
                {
                    if (state.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? restoredPlayer))
                    {
                        restoredPlayer.CurrentRoundScore = roundScore;
                        restoredPlayer.CurrentSongScore = restoredSongScores.GetValueOrDefault(sid, 0);
                        restoredPlayer.LastSongPoints = restoredPlayer.CurrentSongScore > 0 ? restoredPlayer.CurrentSongScore : null;
                        restoredPlayer.LastRoundPoints = restoredPlayer.CurrentSongScore > 0 ? restoredPlayer.CurrentSongScore : null;
                        if (state.ScoringMode == ScoringMode.Absolute && roundScore > 0)
                        {
                            restoredPlayer.RoundScoresByRound[recoveredGameRound] = roundScore;
                        }
                    }
                }

                state.StartedAtUtc = round.StartedAtUtc;
                state.PausedAtUtc = round.PausedAtUtc;
                state.PausedDurationMs = Math.Max(0, round.PausedDurationMs);
                state.DriftAdjustmentMs = round.DriftAdjustmentMs;
                state.LastKnownAudioOffsetMs = Math.Max(0, round.LastKnownAudioOffsetMs);
                state.LastHostHeartbeatUtc = now;

                if (recovered.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary)
                {
                    state.RoundSummaryEnteredAtUtc = now;
                    state.RoundEndDispatched = true;
                    SummaryKind kind = recovered.Status == RoomStatus.SongSummary ? SummaryKind.Song : SummaryKind.Round;
                    (state.LastSummaryDetails, _) = state.BuildDualScoreboards(kind, recovered.Status, roundConfig);
                }

                if (recovered.Status == RoomStatus.Playing && state.HostConnectionIds.Count == 0)
                {
                    state.HostDisconnectedAtUtc = now;
                }

                int titleRank = 0;
                int artistRank = 0;
                Dictionary<string, int> solveSongSums = new(StringComparer.Ordinal);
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
                    solveSongSums[solve.PlayerSessionId] = solveSongSums.GetValueOrDefault(solve.PlayerSessionId, 0) + solve.PointsAwarded;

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

                foreach ((string sid, int songSum) in solveSongSums)
                {
                    if (state.PlayersBySessionId.TryGetValue(sid, out RoomPlayerState? player))
                    {
                        if (player.CurrentSongScore < songSum)
                        {
                            player.CurrentSongScore = songSum;
                        }
                        if (player.CurrentRoundScore < player.CurrentSongScore)
                        {
                            player.CurrentRoundScore = player.CurrentSongScore;
                        }
                        player.LastSongPoints = player.CurrentSongScore;
                        player.LastRoundPoints = player.CurrentSongScore;
                    }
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
        IGameClient targets = RoomBroadcastClients(roomCode);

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
            code =>
            {
                RoomRuntimeState created = new(
                    code,
                    hostUserId,
                    "Host",
                    hostTokenHash,
                    snapshot.TotalRounds,
                    musicSource?.SongsPerRound ?? snapshot.SongsPerRound,
                    musicSource?.ScoringMode ?? snapshot.ScoringMode)
                {
                    ProviderType = string.IsNullOrWhiteSpace(musicSource?.ProviderType) ? "local" : musicSource.ProviderType,
                    ExternalPlaylistId = musicSource?.ExternalPlaylistId,
                    PlaylistTrackIds = musicSource?.PlaylistTrackIds,
                    DisplayTokenHash = musicSource?.DisplayTokenHash,
                    EndSongEarlyEnabled = musicSource?.EndSongEarlyEnabled ?? snapshot.RoomOptions?.EndSongEarlyEnabled ?? true,
                    AutoAdvanceEnabled = musicSource?.AutoAdvanceEnabled ?? snapshot.RoomOptions?.AutoAdvanceEnabled ?? false,
                    SummaryDurationMs = musicSource?.SummaryDurationMs ?? snapshot.RoomOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs,
                    ScoreboardRevealIntervalMs = musicSource?.ScoreboardRevealIntervalMs ?? snapshot.RoomOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs,
                    Status = snapshot.Status,
                    CurrentRoundNumber = snapshot.RoundNumber,
                    CurrentGameRoundNumber = snapshot.GameRoundNumber,
                    CurrentSongNumber = snapshot.SongNumber
                };
                HydrateRoundPlansUnderLock(created, musicSource?.RoundPlans);
                return created;
            });

    private static void ApplyMusicSourceIfMissingUnderLock(
        RoomRuntimeState state,
        RoomMusicSourceMetadata? musicSource)
    {
        if (musicSource is null)
        {
            return;
        }

        if (state.SongsPerRound <= 1 && musicSource.SongsPerRound > 1)
        {
            state.SongsPerRound = musicSource.SongsPerRound;
        }

        if (state.ScoringMode == ScoringMode.Absolute && musicSource.ScoringMode != ScoringMode.Absolute)
        {
            state.ScoringMode = musicSource.ScoringMode;
        }

        state.EndSongEarlyEnabled = musicSource.EndSongEarlyEnabled;
        state.AutoAdvanceEnabled = musicSource.AutoAdvanceEnabled;
        state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(musicSource.SummaryDurationMs);
        state.ScoreboardRevealIntervalMs = ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(musicSource.ScoreboardRevealIntervalMs)
            ? musicSource.ScoreboardRevealIntervalMs
            : ScoreCalculator.DefaultRevealStepIntervalMs;

        if (!string.IsNullOrWhiteSpace(musicSource.ProviderType) &&
            string.Equals(state.ProviderType, "local", StringComparison.OrdinalIgnoreCase))
        {
            state.ProviderType = musicSource.ProviderType;
        }

        state.ExternalPlaylistId ??= musicSource.ExternalPlaylistId;
        state.PlaylistTrackIds ??= musicSource.PlaylistTrackIds;
        state.DisplayTokenHash ??= musicSource.DisplayTokenHash;
        HydrateRoundPlansUnderLock(state, musicSource.RoundPlans);
    }

    private static void HydrateRoundPlansUnderLock(
        RoomRuntimeState state,
        IReadOnlyList<RoomRoundPlanSpec>? specs)
    {
        if (state.RoundPlans.Count > 0 || specs is not { Count: > 0 })
        {
            return;
        }

        foreach (RoomRoundPlanSpec spec in specs.OrderBy(s => s.GameRoundNumber))
        {
            state.RoundPlans.Add(new RoomRoundPlanState
            {
                GameRoundNumber = spec.GameRoundNumber,
                ProviderType = spec.ProviderType,
                ExternalPlaylistId = spec.ExternalPlaylistId,
                PlaylistName = spec.PlaylistName,
                PlaylistTrackIds = spec.PlaylistTrackIds,
                QueuedTrackIds = spec.QueuedTrackIds is { Count: > 0 } ? [.. spec.QueuedTrackIds] : [],
                ConfiguredSongsCount = spec.ConfiguredSongsCount,
                EffectiveSongsCount = spec.EffectiveSongsCount,
                IsCappedToPlaylist = spec.IsCappedToPlaylist
            });
        }
    }

    private static void SyncRoundPlanProgressFromRecoveryUnderLock(RoomRuntimeState state)
    {
        foreach (RoomRoundPlanState plan in state.RoundPlans)
        {
            if (plan.GameRoundNumber < state.CurrentGameRoundNumber)
            {
                plan.IsCompleted = true;
                plan.PlayedSongsCount = plan.EffectiveSongsCount;
            }
            else if (plan.GameRoundNumber == state.CurrentGameRoundNumber && state.CurrentGameRoundNumber > 0)
            {
                bool roundFinished = state.Status is RoomStatus.RoundSummary or RoomStatus.Finished;
                plan.IsCompleted = roundFinished;
                plan.PlayedSongsCount = state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished
                    ? state.CurrentSongNumber
                    : Math.Max(0, state.CurrentSongNumber - 1);
            }
        }
    }

    private RoomRuntimeState RequireRoom(string roomCode)
    {
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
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

    private IGameClient RoomBroadcastClients(string roomCode) =>
        _hubContext.Clients.Groups(
            GameGroupNames.HostGroup(roomCode),
            GameGroupNames.DisplayGroup(roomCode),
            GameGroupNames.PlayersGroup(roomCode));

    private IGameClient HostAndDisplayClients(string roomCode) =>
        _hubContext.Clients.Groups(
            GameGroupNames.HostGroup(roomCode),
            GameGroupNames.DisplayGroup(roomCode));

    private async Task BindHostConnectionAsync(
        RoomRuntimeState state,
        string connectionId,
        CancellationToken cancellationToken)
    {
        await UnbindIfChangedAsync(connectionId, state.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            state.HostConnectionIds.Add(connectionId);
            state.HostDisconnectedAtUtc = null;
            _connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null);
        }
        finally
        {
            state.SyncLock.Release();
        }
    }

    private async Task UnbindIfChangedAsync(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId,
        CancellationToken cancellationToken)
    {
        if (!_connections.TryGetValue(connectionId, out ConnectionBinding? existing))
        {
            return;
        }

        if (string.Equals(existing.RoomCode, targetRoomCode, StringComparison.Ordinal) &&
            existing.Role == role &&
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
