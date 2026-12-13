using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Lifecycle;
using Musically.API.Game.Queue;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game;

/// <summary>
/// Authoritative in-memory game engine coordinating active round progression,
/// 250ms reveal ticks, host drift/pause/resume sync, non-blocking guess evaluation, and crash recovery.
/// </summary>
public sealed class RoomEngineService : IDisposable
{
    private static readonly TimeSpan AbandonedRoomThreshold = TimeSpan.FromSeconds(5);

    private readonly RoomRegistry _registry;
    private readonly RoomBroadcaster _broadcaster;
    private readonly RoomLifecycleService _roomLifecycleService;
    private readonly IRoundStore _roundStore;
    private readonly IPlaybackStateStore _playbackState;
    private readonly IRoomLifecycleStore _roomLifecycle;
    private readonly IPlayerPresenceStore _playerPresence;
    private readonly IRoomRecoveryStore _roomRecovery;
    private readonly ISolveEventSink _solveEventSink;
    private readonly ILogger<RoomEngineService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IMusicProviderRegistry? _providerRegistry;

    private int _hasCompletedStartupRecovery;

    [ActivatorUtilitiesConstructor]
    public RoomEngineService(
        RoomRegistry registry,
        RoomBroadcaster broadcaster,
        RoomLifecycleService roomLifecycleService,
        IRoundStore roundStore,
        IPlaybackStateStore playbackState,
        IRoomLifecycleStore roomLifecycle,
        IPlayerPresenceStore playerPresence,
        IRoomRecoveryStore roomRecovery,
        ISolveEventSink solveEventSink,
        ILogger<RoomEngineService>? logger = null,
        TimeProvider? timeProvider = null,
        IMusicProviderRegistry? providerRegistry = null)
    {
        _registry = registry;
        _broadcaster = broadcaster;
        _roomLifecycleService = roomLifecycleService;
        _roundStore = roundStore;
        _playbackState = playbackState;
        _roomLifecycle = roomLifecycle;
        _playerPresence = playerPresence;
        _roomRecovery = roomRecovery;
        _solveEventSink = solveEventSink;
        _logger = logger ?? NullLogger<RoomEngineService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _providerRegistry = providerRegistry;
    }

    public string OwnerInstanceId => _registry.OwnerInstanceId;

    public static string ResolveOwnerInstanceId() => RoomRegistry.ResolveOwnerInstanceId();

    public bool TryGetRoom(string roomCode, out RoomRuntimeState? state)
    {
        string normalized = GameGroupNames.NormalizeRoomCode(roomCode);
        return _registry.Rooms.TryGetValue(normalized, out state);
    }

    public Task LinkClaimedPlayerSessionAsync(
        string playerSessionId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        _roomLifecycleService.LinkClaimedPlayerSessionAsync(playerSessionId, userId, cancellationToken);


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
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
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

        await _broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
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

        RoomRuntimeState state = _registry.RequireRoom(roomCode);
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
            await _broadcaster.Room(state.RoomCode).ScoreboardRevealCompleted();
        }
    }

    public async Task<RoomScoreboardsDto> GetRoomScoreboardsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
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

        _registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state);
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

        state ??= _registry.Rooms.GetOrAdd(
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
                updatedQueue = QueueValidationHelpers.BuildRoomQueueUnderLock(state);
            }
        }
        finally
        {
            state.SyncLock.Release();
        }

        IGameClient hostClient = _broadcaster.Host(normalizedCode);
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


    public async Task ConfirmPlaybackStartedAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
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
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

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

        IGameClient clients = _broadcaster.Room(state.RoomCode);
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
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int elapsedMs;
        int lastKnownOffsetMs;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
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

        await _broadcaster.Room(state.RoomCode).RoundPaused(roundId, elapsedMs);
    }

    public async Task SkipCurrentSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        EndRoundTickAction endAction;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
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
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        bool driftAdjusted = false;
        int driftAdjustmentMs = 0;
        int lastKnownAudioOffsetMs = 0;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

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
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        int elapsedMs;
        int pausedDurationMs;
        bool driftAdjusted;
        int driftAdjustmentMs;
        int lastKnownAudioOffsetMs;

        await state.SyncLock.WaitAsync(cancellationToken);
        try
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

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

        await _broadcaster.Room(state.RoomCode)
            .RoundResumed(roundId, elapsedMs);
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
        RoomRuntimeState state = _registry.RequireRoom(roomCode);
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        IGameClient targetCaller = caller
            ?? (connectionId is not null
                ? _broadcaster.Client(connectionId)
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
        await _broadcaster.Host(roomCode)
            .PlayerSolvedNotification(
                accepted.PublicPlayerId,
                accepted.DisplayName,
                targetWire,
                accepted.PointsAwarded,
                accepted.TotalScore,
                accepted.SolveTimeMs,
                accepted.FullySolved);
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

        foreach (RoomRuntimeState state in _registry.Rooms.Values)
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
                FinishGameSummaryAction finish => _roomLifecycleService.FinishGameCoreAsync(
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
        foreach (RoomRuntimeState state in _registry.Rooms.Values)
        {
            if (state.Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary)
            {
                activeRoomCodes.Add(state.RoomCode);
            }
        }

        if (activeRoomCodes.Count > 0)
        {
            await _roomLifecycle.UpdateHeartbeatsAsync(activeRoomCodes, _registry.OwnerInstanceId, cancellationToken);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            foreach (string code in activeRoomCodes)
            {
                if (_registry.Rooms.TryGetValue(code, out RoomRuntimeState? state))
                {
                    state.LastHeartbeatPersistedUtc = now;
                }
            }
        }

        bool isStartupSweep = Interlocked.Exchange(ref _hasCompletedStartupRecovery, 1) == 0;
        IReadOnlyList<RecoveredRoomRecord> claimed = await _roomRecovery.ClaimAbandonedActiveRoomsAsync(
            _registry.OwnerInstanceId,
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
            RevealCharactersTickAction reveal => _broadcaster.BroadcastRevealChunksAsync(state.RoomCode, reveal.RoundId, reveal.Reveals),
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
            snapshots = state.BuildPlayerScoreSnapshots(activeRound);
        }
        else
        {
            summaryKind = isGameFinished ? SummaryKind.Game : SummaryKind.Round;
            nextStatus = isGameFinished ? RoomStatus.Finished : RoomStatus.RoundSummary;
            snapshots = state.FinalizeRoundScores(activeRound, markCompleted: true);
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

        await _broadcaster.Room(roomCode)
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

        IGameClient clients = _broadcaster.Room(roomCode);
        IReadOnlyList<PlayerSummaryDto> broadcastTop15 = end.RoundLeaderboardTop15 ?? end.Summary.PrimaryTop;
        await clients.RoundEnded(end.RoundId, end.CleanTitle, end.ArtistName, end.AlbumArtUrl, broadcastTop15);
        await clients.StageSummaryUpdated(end.Summary);
        if (end.IsGameFinished)
        {
            await clients.GameEnded(end.TotalRounds, broadcastTop15);
        }

        if (_registry.Rooms.TryGetValue(roomCode, out RoomRuntimeState? state))
        {
            RoomQueueDto? updatedQueue = null;
            await state.SyncLock.WaitAsync(cancellationToken);
            try
            {
                if (state.RoundPlans.Count > 0)
                {
                    updatedQueue = QueueValidationHelpers.BuildRoomQueueUnderLock(state);
                }
            }
            finally
            {
                state.SyncLock.Release();
            }

            if (updatedQueue is not null)
            {
                await _broadcaster.Host(roomCode).RoomQueueUpdated(updatedQueue);
            }
        }
    }

    private async Task ReconstructRecoveredRoomAsync(
        RecoveredRoomRecord recovered,
        CancellationToken cancellationToken)
    {
        bool addedNew = false;
        RoomRuntimeState state = _registry.Rooms.GetOrAdd(recovered.RoomCode, _ =>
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
            RoomRegistry.HydrateRoundPlansUnderLock(created, recovered.RoundPlans);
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
            RoomRegistry.HydrateRoundPlansUnderLock(state, recovered.RoundPlans);
            RoomRegistry.SyncRoundPlanProgressFromRecoveryUnderLock(state);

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
            _registry.OwnerInstanceId);

        if (catchUpReveals is { Count: > 0 } && roundId != Guid.Empty)
        {
            await _broadcaster.BroadcastRevealChunksAsync(recovered.RoomCode, roundId, catchUpReveals);
        }
    }


    public void Dispose() => _registry.Dispose();
}
