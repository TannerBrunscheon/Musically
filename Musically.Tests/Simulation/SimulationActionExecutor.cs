using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Guessing;
using Musically.API.Game.Playback;
using Musically.API.Game.Shared;
using Musically.API.Game.Stage;
using Musically.API.Game.Tick;
using Musically.API.Gateways;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Security;

namespace Musically.Tests.Simulation;

internal sealed record SimulationOptions(
    bool AllowMidGameCrashReplay = true,
    bool AllowNonDeterministicQueueOps = true,
    double DriftAndDisconnectWeight = 1.0,
    int MaxSteps = 320);

internal sealed class SimulationActionExecutor
{
    public const string HostToken = "sim-host-secret-token";
    public static readonly string HostTokenHash = SecurityGuards.HashHostToken(HostToken);
    public const string RecoveredHostToken = "sim-host-recovered-token";
    public static readonly string RecoveredHostTokenHash = SecurityGuards.HashHostToken(RecoveredHostToken);
    public const string InitialDisplayToken = "sim-display-secret-token";
    public static readonly string InitialDisplayTokenHash = SecurityGuards.HashHostToken(InitialDisplayToken);
    private readonly Random _rng;
    private readonly SimulationClock _clock;
    private readonly SimulationOptions _options;
    private readonly ConcurrentDictionary<string, ConnectionBinding> _connections = new(StringComparer.Ordinal);
    private readonly List<string> _playerSids = [];
    private readonly Guid _hostUserId;
    private string _activeHostToken = HostToken;
    private bool _hostConnected = true;
    private bool _displayConnected;
    private int _playerCounter;
    private int _stepCounter;

    public SimulationActionExecutor(int seed, SimulationClock clock, SimulationOptions options)
    {
        _rng = new Random(seed);
        _clock = clock;
        _options = options;
        _hostUserId = NextSeededGuid();
    }

    public RoomRuntimeState CreateInitialRoom()
    {
        int totalRounds = _rng.Next(1, 4);
        int songsPerRound = _rng.Next(1, 4);
        ScoringMode scoringMode = _rng.Next(2) == 0 ? ScoringMode.Absolute : ScoringMode.Relative;
        bool autoAdvance = _rng.Next(2) == 0;
        bool endSongEarly = _rng.Next(2) == 0;
        int summaryDurationMs = RoomOptionsNormalizer.ClampSummaryDurationMs(_rng.Next(3000, 12000));
        int revealIntervalMs = ScoreCalculator.AllowedRevealStepIntervalsMs[_rng.Next(ScoreCalculator.AllowedRevealStepIntervalsMs.Length)];
        string roomCode = $"SIM{_rng.Next(100, 999)}";

        HashSet<Guid> used = [];
        Guid[] poolIds = SimulationControlActions.CatalogTracks.Select(t => t.TrackId).ToArray();
        List<RoomRoundPlanSpec> specs = new(totalRounds);
        for (int r = 1; r <= totalRounds; r++)
        {
            List<Guid> queued = RoomQueuePlanner.MaterializeRoundQueue(poolIds, songsPerRound, used, _rng);
            specs.Add(new RoomRoundPlanSpec(r, "local", null, "Sim Pack", songsPerRound, queued.Count, false, poolIds, queued));
        }

        DateTimeOffset now = _clock.UtcNow;
        RoomRuntimeState state = new(
            roomCode,
            _hostUserId,
            "SimHost",
            HostTokenHash,
            totalRounds,
            songsPerRound,
            scoringMode,
            now);

        state.RecordAndApplyEvent(
            new RoomCreatedEvent(
                _hostUserId,
                "SimHost",
                HostTokenHash,
                totalRounds,
                songsPerRound,
                new RoomOptionsDto(
                    new ScoringRulesDto(ScoringMode: scoringMode),
                    new RevealRulesDto(),
                    new MatchingRulesDto(),
                    new PacingRulesDto(EndSongEarlyMode: endSongEarly ? EndSongEarlyMode.AllSolved : EndSongEarlyMode.Off),
                    autoAdvance,
                    summaryDurationMs,
                    revealIntervalMs),
                InitialDisplayToken,
                InitialDisplayTokenHash,
                "local",
                null,
                poolIds,
                specs,
                SimulationControlActions.CatalogTracks),
            now);

        state.HostConnectionIds.Add("conn-host-0");
        _connections["conn-host-0"] = new ConnectionBinding(roomCode, ConnectionRole.Host, null);

        int initialPlayers = _rng.Next(2, 6);
        for (int i = 0; i < initialPlayers; i++)
        {
            JoinNewPlayer(state);
        }

        return state;
    }

    public (RoomRuntimeState State, bool RanRoomTick) ExecuteNextStep(RoomRuntimeState state, int step)
    {
        _stepCounter = step;

        // Occasional mid-game crash & event-stream replay recovery
        if (_options.AllowMidGameCrashReplay &&
            step >= 6 &&
            state.Status != RoomStatus.Finished &&
            _rng.NextDouble() < 0.04)
        {
            RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes.ToArray());
            RebindActiveConnectionsAfterReplay(replayed);
            return (replayed, false);
        }

        switch (state.Status)
        {
            case RoomStatus.Lobby:
                ExecuteLobbyStep(state);
                return (state, false);
            case RoomStatus.Buffering:
                PlaybackDecisions.DecideConfirmPlaybackStarted(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
                return (state, false);
            case RoomStatus.Playing:
                return (state, ExecutePlayingStep(state));
            case RoomStatus.Paused:
                ExecutePausedStep(state);
                return (state, false);
            case RoomStatus.SongSummary or RoomStatus.RoundSummary:
                ExecuteSummaryStep(state);
                return (state, false);
            default:
                return (state, false);
        }
    }

    public void ForceFinishIfActive(RoomRuntimeState state)
    {
        if (state.IsPlaying || state.IsPaused)
        {
            GameFlowDecisions.TransitionToRoundSummary(state, state.CurrentRound!, _clock.UtcNow);
        }
        else if (state.Status == RoomStatus.Buffering)
        {
            PlaybackDecisions.DecideConfirmPlaybackStarted(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
            GameFlowDecisions.TransitionToRoundSummary(state, state.CurrentRound!, _clock.UtcNow);
        }
        else if (state.Status == RoomStatus.Lobby)
        {
            StartNextRound(state);
            PlaybackDecisions.DecideConfirmPlaybackStarted(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
            GameFlowDecisions.TransitionToRoundSummary(state, state.CurrentRound!, _clock.UtcNow);
        }

        if (state.IsSummaryPhase)
        {
            state.RecordAndApplyEvent(new SummaryAutoAdvanceResetEvent(ResetSummaryTimer: false), _clock.UtcNow);
            LifecycleDecisions.DecideFinishGame(state, _hostUserId, _activeHostToken, allowAutoAdvance: true, _clock.UtcNow);
        }
    }

    private void ExecuteLobbyStep(RoomRuntimeState state)
    {
        double roll = _rng.NextDouble();
        if (roll < 0.18 && _playerSids.Count < 8)
        {
            JoinNewPlayer(state);
        }
        else if (roll < 0.30)
        {
            TryClaimRandomGuest(state);
        }
        else if (roll < 0.42)
        {
            TryMutateQueueOrPlaylist(state);
        }
        else if (roll < 0.54)
        {
            UpdateRandomOptions(state, allowScoringModeChange: true);
        }
        else if (roll < 0.62)
        {
            string displayConnId = $"conn-stage-{_stepCounter}";
            StageDisplayDecisions.DecideJoinDisplay(state, InitialDisplayToken, displayConnId, _clock.UtcNow);
            _connections[displayConnId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Display, null);
            _displayConnected = true;
        }
        else
        {
            StartNextRound(state);
        }
    }

    private bool ExecutePlayingStep(RoomRuntimeState state)
    {
        double driftBias = _options.DriftAndDisconnectWeight;
        double roll = _rng.NextDouble();

        if (roll < 0.34)
        {
            _clock.AdvanceMs(_rng.Next(250, 2600));
            RoomTickDecisions.EvaluateRoomTick(state, _clock.UtcNow);
            return true;
        }

        if (roll < 0.58)
        {
            SubmitRandomGuess(state);
            return false;
        }

        if (roll < 0.58 + 0.12 * driftBias)
        {
            int currentElapsed = state.ComputeEffectiveElapsedMs(_clock.UtcNow);
            int spike = _rng.Next(2) == 0 ? _rng.Next(500, 2200) : -_rng.Next(500, 2200);
            int reportedAudio = Math.Max(0, currentElapsed + spike);
            PlaybackDecisions.DecideSyncPlaybackTime(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, reportedAudio, _clock.UtcNow);
            return false;
        }

        if (roll < 0.58 + 0.20 * driftBias)
        {
            if (_hostConnected)
            {
                DisconnectHost(state);
                _clock.AdvanceMs(_rng.Next(3100, 4200));
                RoomTickDecisions.EvaluateRoomTick(state, _clock.UtcNow);
                return true;
            }
            else
            {
                _clock.AdvanceMs(6200);
                RoomTickDecisions.EvaluateRoomTick(state, _clock.UtcNow);
                return true;
            }
        }

        if (roll < 0.86)
        {
            PlaybackDecisions.DecidePausePlayback(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
            return false;
        }

        if (roll < 0.93)
        {
            TryModerateActiveRoom(state);
            return false;
        }

        PlaybackDecisions.DecideSkipCurrentSong(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
        return false;
    }

    private void ExecutePausedStep(RoomRuntimeState state)
    {
        _clock.AdvanceMs(_rng.Next(250, 3000));
        if (!_hostConnected)
        {
            ReconnectOrRecoverHost(state);
        }

        double roll = _rng.NextDouble();
        if (roll < 0.72)
        {
            int currentElapsed = state.ComputeEffectiveElapsedMs(_clock.UtcNow);
            int drift = _rng.Next(2) == 0 ? _rng.Next(-1500, 1800) : 0;
            int audioMs = Math.Max(0, currentElapsed + drift);
            PlaybackDecisions.DecideResumePlayback(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, audioMs, _clock.UtcNow);
        }
        else if (roll < 0.85)
        {
            TryModerateActiveRoom(state);
        }
        else
        {
            PlaybackDecisions.DecideSkipCurrentSong(state, _hostUserId, _activeHostToken, state.CurrentRound!.RoundId, _clock.UtcNow);
        }
    }

    private void ExecuteSummaryStep(RoomRuntimeState state)
    {
        _clock.AdvanceMs(_rng.Next(400, 4500));
        double roll = _rng.NextDouble();

        if (roll < 0.20)
        {
            GameFlowDecisions.DecideCompleteScoreboardReveal(state, _hostUserId, _activeHostToken, _clock.UtcNow);
        }
        else if (roll < 0.34)
        {
            TryMutateQueueOrPlaylist(state);
        }
        else if (roll < 0.46)
        {
            TryModerateActiveRoom(state);
        }
        else if (roll < 0.54)
        {
            UpdateRandomOptions(state, allowScoringModeChange: false);
        }
        else if (roll < 0.62 && state.AutoAdvanceEnabled)
        {
            SummaryTickOutcome outcome = SummaryTickDecisions.EvaluateSummaryTick(state, _clock.UtcNow);
            if (outcome is FinishGameSummaryAction)
            {
                LifecycleDecisions.DecideFinishGame(state, _hostUserId, _activeHostToken, allowAutoAdvance: true, _clock.UtcNow);
            }
            else if (outcome is AdvanceRoundSummaryAction)
            {
                if (_rng.NextDouble() < 0.25)
                {
                    SummaryTickDecisions.ResetAutoAdvanceAfterFailure(state, _clock.UtcNow);
                }
                else
                {
                    state.RecordAndApplyEvent(new SummaryAutoAdvanceResetEvent(ResetSummaryTimer: false), _clock.UtcNow);
                    StartNextRound(state);
                }
            }
        }
        else
        {
            AdvanceOrFinishFromSummary(state);
        }
    }

    private void AdvanceOrFinishFromSummary(RoomRuntimeState state)
    {
        int activeRound = Math.Max(1, state.CurrentGameRoundNumber);
        bool hasMoreSongs = state.CurrentSongNumber < state.GetEffectiveSongsInRound(activeRound);
        bool hasMoreRounds = activeRound < state.TotalRounds;
        if (!hasMoreSongs && !hasMoreRounds)
        {
            LifecycleDecisions.DecideFinishGame(state, _hostUserId, _activeHostToken, allowAutoAdvance: false, _clock.UtcNow);
            return;
        }

        if (_rng.NextDouble() < 0.15)
        {
            LifecycleDecisions.DecideFinishGame(state, _hostUserId, _activeHostToken, allowAutoAdvance: false, _clock.UtcNow);
            return;
        }

        StartNextRound(state);
    }

    private void StartNextRound(RoomRuntimeState state)
    {
        if (state.CurrentGameRoundNumber == 0 && state.DisplayConnectionIds.Count == 0)
        {
            state.DisplayConnectionIds.Add("conn-stage-sim");
        }
        StartRoundPreparation prep = GameFlowDecisions.PrepareStartNextRound(state, _hostUserId, _activeHostToken, allowAutoAdvance: false);
        Guid trackId = prep.PreferredTrackId ?? SimulationControlActions.CatalogTracks[0].TrackId;
        SelectedTrack track = state.TrackMetadataById.GetValueOrDefault(trackId) ?? SimulationControlActions.CatalogTracks[0];
        Guid roundId = NextSeededGuid();
        int revealSeed = _rng.Next(1, int.MaxValue);

        state.RecordAndApplyEvent(
            new RoundStartedEvent(roundId, prep.NextRoundNumber, prep.NextGameRoundNumber, prep.NextSongNumber, track, revealSeed),
            _clock.UtcNow);
    }

    private void SubmitRandomGuess(RoomRuntimeState state)
    {
        List<RoomPlayerState> eligible = state.PlayersBySessionId.Values.Where(p => p.IsConnected).ToList();
        if (eligible.Count == 0 || state.CurrentRound is null)
        {
            return;
        }

        RoomPlayerState player = eligible[_rng.Next(eligible.Count)];
        int kind = _rng.Next(4);
        string guess = kind switch
        {
            0 => state.CurrentRound.CleanTitle,
            1 => state.CurrentRound.ArtistName,
            2 => state.CurrentRound.CleanTitle.Length > 3 ? state.CurrentRound.CleanTitle[..^1] : state.CurrentRound.CleanTitle,
            _ => "completely wrong guess abc"
        };

        GuessEvaluationDecisions.EvaluateGuess(state, player.PlayerSessionId, state.CurrentRound.RoundId, guess, _clock.UtcNow);
    }

    private void TryMutateQueueOrPlaylist(RoomRuntimeState state) =>
        SimulationControlActions.TryMutateQueueOrPlaylist(
            state,
            _rng,
            _hostUserId,
            _activeHostToken,
            _options.AllowNonDeterministicQueueOps,
            _clock.UtcNow);

    private void UpdateRandomOptions(RoomRuntimeState state, bool allowScoringModeChange) =>
        SimulationControlActions.UpdateRandomOptions(
            state,
            _rng,
            _hostUserId,
            _activeHostToken,
            allowScoringModeChange,
            _clock.UtcNow);

    private void TryModerateActiveRoom(RoomRuntimeState state) =>
        SimulationControlActions.TryModerateActiveRoom(
            state,
            _rng,
            _hostUserId,
            _activeHostToken,
            _connections,
            _playerSids,
            _clock.UtcNow);

    private void JoinNewPlayer(RoomRuntimeState state)
    {
        _playerCounter++;
        string sid = $"sim-sid-{_playerCounter}-{NextSeededGuid():N}";
        Guid pubId = NextSeededGuid();
        Guid? userId = _rng.Next(2) == 0 ? NextSeededGuid() : null;
        string name = $"Player{_playerCounter}";
        string connId = $"conn-p-{_playerCounter}";

        state.RecordAndApplyEvent(new PlayerJoinedEvent(sid, pubId, userId, name, 0), _clock.UtcNow);
        state.PlayersBySessionId[sid].ConnectionIds.Add(connId);
        _connections[connId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Player, sid);
        _playerSids.Add(sid);
    }

    private void TryClaimRandomGuest(RoomRuntimeState state)
    {
        RoomPlayerState? guest = state.PlayersBySessionId.Values.FirstOrDefault(p => !p.UserId.HasValue);
        if (guest is not null)
        {
            LifecycleDecisions.DecideLinkClaimedPlayer(state, guest.PlayerSessionId, NextSeededGuid(), _clock.UtcNow);
        }
    }

    private void DisconnectHost(RoomRuntimeState state) =>
        _hostConnected = SimulationControlActions.DisconnectHost(state, _connections, _clock.UtcNow);

    private void ReconnectOrRecoverHost(RoomRuntimeState state)
    {
        bool recover = _rng.Next(2) == 0;
        if (recover)
        {
            _activeHostToken = RecoveredHostToken;
            state.RecordAndApplyEvent(new HostTokenRecoveredEvent(_hostUserId, RecoveredHostTokenHash), _clock.UtcNow);
        }
        else
        {
            string activeHash = _activeHostToken == HostToken ? HostTokenHash : RecoveredHostTokenHash;
            state.RecordAndApplyEvent(new HostJoinedEvent(_hostUserId, activeHash), _clock.UtcNow);
        }

        string connId = $"conn-host-rejoin-{_stepCounter}";
        state.HostConnectionIds.Add(connId);
        _connections[connId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Host, null);
        _hostConnected = true;
    }

    private void RebindActiveConnectionsAfterReplay(RoomRuntimeState replayed) =>
        SimulationControlActions.RebindActiveConnectionsAfterReplay(replayed, _connections, _hostConnected, _displayConnected);

    private Guid NextSeededGuid()
    {
        Span<byte> bytes = stackalloc byte[16];
        _rng.NextBytes(bytes);
        return new Guid(bytes);
    }
}
