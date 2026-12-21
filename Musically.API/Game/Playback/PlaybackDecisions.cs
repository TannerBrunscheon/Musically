using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Playback;

/// <summary>
/// [Layer 2] Dispatch payload emitted when confirming playback start inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record ConfirmPlaybackDispatch(
    int RoundNumber,
    int TotalRounds,
    string InitialTitleMask,
    string InitialArtistMask,
    int DurationMs,
    SongContextDto SongContext);

/// <summary>
/// [Layer 2] Dispatch payload emitted when pausing playback inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record PausePlaybackDispatch(int ElapsedMs, int LastKnownOffsetMs);

/// <summary>
/// [Layer 2] Dispatch payload emitted when syncing playback drift inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record SyncPlaybackDispatch(
    bool DriftAdjusted,
    int DriftAdjustmentMs,
    int LastKnownAudioOffsetMs);

/// <summary>
/// [Layer 2] Dispatch payload emitted when resuming playback inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Feature)]
internal sealed record ResumePlaybackDispatch(
    int ElapsedMs,
    int PausedDurationMs,
    bool DriftAdjusted,
    int DriftAdjustmentMs,
    int LastKnownAudioOffsetMs);

/// <summary>
/// [Layer 2] Pure state-transition decisions for confirming, pausing, syncing, and resuming playback.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure playback state transition decisions")]
internal static class PlaybackDecisions
{
    public static ConfirmPlaybackDispatch DecideConfirmPlaybackStarted(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        if (state.Status != RoomStatus.Buffering || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
        {
            throw new InvalidOperationException("Round is not awaiting playback confirmation.");
        }

        state.RecordAndApplyEvent(new PlaybackStartedEvent(roundId), nowUtc);

        int activeGameRound = Math.Max(1, state.CurrentGameRoundNumber);
        bool hidePlaylistNames = state.Options.Theme?.HidePlaylistNames ?? true;
        SongContextDto songContext = new(
            roundId,
            activeGameRound,
            state.TotalRounds,
            Math.Max(1, state.CurrentSongNumber),
            state.GetEffectiveSongsInRound(activeGameRound),
            hidePlaylistNames ? null : state.GetRoundPlan(activeGameRound)?.PlaylistName,
            state.ScoringMode);

        return new ConfirmPlaybackDispatch(
            state.CurrentRoundNumber,
            state.TotalRounds,
            state.CurrentRound.InitialTitleMask,
            state.CurrentRound.InitialArtistMask,
            state.CurrentRound.DurationMs,
            songContext);
    }

    public static PausePlaybackDispatch DecidePausePlayback(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (!state.IsPlaying || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
        {
            throw new InvalidOperationException("Round is not currently playing.");
        }

        int elapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);
        state.RecordAndApplyEvent(new PlaybackPausedEvent(roundId, elapsedMs, elapsedMs), nowUtc);
        return new PausePlaybackDispatch(elapsedMs, elapsedMs);
    }

    public static EndRoundTickAction DecideSkipCurrentSong(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (!state.IsActiveSongPhase || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
        {
            throw new InvalidOperationException("No matching active song is in progress to skip.");
        }

        if (state.RoundEndDispatched)
        {
            throw new InvalidOperationException("Song completion is already in progress.");
        }

        return RoundEndTransition.TransitionToRoundSummary(state, state.CurrentRound, nowUtc);
    }

    public static SyncPlaybackDispatch? DecideSyncPlaybackTime(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        if (state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
        {
            throw new InvalidOperationException("Round ID does not match the active round.");
        }

        if (!state.IsPlaying)
        {
            return null;
        }

        int clampedAudioMs = Math.Max(0, audioCurrentTimeMs);
        int serverElapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);
        int deltaMs = clampedAudioMs - serverElapsedMs;
        bool driftAdjusted = Math.Abs(deltaMs) > RoomRuntimeState.DriftThresholdMs;

        state.RecordAndApplyEvent(
            new PlaybackDriftAdjustedEvent(roundId, clampedAudioMs, deltaMs),
            nowUtc);

        int driftAdjustmentMs = (int)Math.Clamp(state.DriftAdjustmentMs, int.MinValue, int.MaxValue);
        return new SyncPlaybackDispatch(driftAdjusted, driftAdjustmentMs, state.LastKnownAudioOffsetMs);
    }

    public static ResumePlaybackDispatch DecideResumePlayback(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        if (!state.IsPaused || state.CurrentRound is null || state.CurrentRound.RoundId != roundId)
        {
            throw new InvalidOperationException("Round is not paused.");
        }

        long pauseDelta = state.PausedAtUtc.HasValue
            ? Math.Max(0L, (long)Math.Floor((nowUtc - state.PausedAtUtc.Value).TotalMilliseconds))
            : 0L;

        state.RecordAndApplyEvent(new PlaybackResumedEvent(roundId, pauseDelta), nowUtc);

        int clampedAudioMs = Math.Max(0, audioCurrentTimeMs);
        int serverElapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);
        int deltaMs = clampedAudioMs - serverElapsedMs;
        bool driftAdjusted = Math.Abs(deltaMs) > RoomRuntimeState.DriftThresholdMs;

        state.RecordAndApplyEvent(
            new PlaybackDriftAdjustedEvent(roundId, clampedAudioMs, deltaMs),
            nowUtc);

        int elapsedMs = state.ComputeEffectiveElapsedMs(nowUtc);
        int pausedDurationMs = (int)Math.Clamp(state.PausedDurationMs, 0, int.MaxValue);
        int driftAdjustmentMs = (int)Math.Clamp(state.DriftAdjustmentMs, int.MinValue, int.MaxValue);

        return new ResumePlaybackDispatch(
            elapsedMs,
            pausedDurationMs,
            driftAdjusted,
            driftAdjustmentMs,
            state.LastKnownAudioOffsetMs);
    }
}
