using Musically.API.Contracts;
using Musically.API.Game.Events;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Shared lock-free helpers for creating, hydrating, and host-binding <see cref="RoomRuntimeState"/> instances inside grain turns.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomStateHydration
{
    public static RoomRuntimeState CreateFromSnapshot(
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource,
        IRoomEventSink? eventSink)
    {
        RoomOptionsDto hydratedOptions = new(
            musicSource?.ScoringMode ?? snapshot.ScoringMode,
            musicSource?.EndSongEarlyEnabled ?? snapshot.RoomOptions?.EndSongEarlyEnabled ?? true,
            musicSource?.AutoAdvanceEnabled ?? snapshot.RoomOptions?.AutoAdvanceEnabled ?? false,
            musicSource?.SummaryDurationMs ?? snapshot.RoomOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs,
            musicSource?.ScoreboardRevealIntervalMs ?? snapshot.RoomOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs);

        RoomRuntimeState created = new(
            snapshot.RoomCode,
            hostUserId,
            "Host",
            hostTokenHash,
            snapshot.TotalRounds,
            musicSource?.SongsPerRound ?? snapshot.SongsPerRound,
            options: hydratedOptions)
        {
            ProviderType = string.IsNullOrWhiteSpace(musicSource?.ProviderType) ? "local" : musicSource.ProviderType,
            ExternalPlaylistId = musicSource?.ExternalPlaylistId,
            PlaylistTrackIds = musicSource?.PlaylistTrackIds,
            DisplayTokenHash = musicSource?.DisplayTokenHash,
            CurrentRoundNumber = snapshot.RoundNumber,
            CurrentGameRoundNumber = snapshot.GameRoundNumber,
            CurrentSongNumber = snapshot.SongNumber
        };
        created.HydrateRecoveredStatus(snapshot.Status);
        HydrateRoundPlans(created, musicSource?.RoundPlans);
        created.AttachEventSink(eventSink);
        return created;
    }

    public static void ApplyMusicSourceIfMissing(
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

        ScoringMode nextScoringMode = state.ScoringMode == ScoringMode.Absolute && musicSource.ScoringMode != ScoringMode.Absolute
            ? musicSource.ScoringMode
            : state.ScoringMode;

        if (!state.EventStream.Envelopes.Any(e => e.Payload.Value is RoomCreatedEvent or RoomOptionsUpdatedEvent))
        {
            int intervalMs = ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(musicSource.ScoreboardRevealIntervalMs)
                ? musicSource.ScoreboardRevealIntervalMs
                : ScoreCalculator.DefaultRevealStepIntervalMs;
            state.Options = RoomRuntimeState.NormalizeOptions(new RoomOptionsDto(
                nextScoringMode,
                musicSource.EndSongEarlyEnabled,
                musicSource.AutoAdvanceEnabled,
                musicSource.SummaryDurationMs,
                intervalMs));
        }
        else if (nextScoringMode != state.ScoringMode)
        {
            state.Options = state.Options with { ScoringMode = nextScoringMode };
        }

        if (!string.IsNullOrWhiteSpace(musicSource.ProviderType) &&
            string.Equals(state.ProviderType, "local", StringComparison.OrdinalIgnoreCase))
        {
            state.ProviderType = musicSource.ProviderType;
        }

        state.ExternalPlaylistId ??= musicSource.ExternalPlaylistId;
        state.PlaylistTrackIds ??= musicSource.PlaylistTrackIds;
        state.DisplayTokenHash ??= musicSource.DisplayTokenHash;
        HydrateRoundPlans(state, musicSource.RoundPlans);
    }

    public static void HydrateRoundPlans(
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

    public static void SyncRoundPlanProgressFromRecovery(RoomRuntimeState state)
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
                plan.PlayedSongsCount = state.IsSummaryOrFinishedPhase
                    ? state.CurrentSongNumber
                    : Math.Max(0, state.CurrentSongNumber - 1);
            }
        }
    }

    public static RoomSyncSnapshotDto BindJoinedHost(
        RoomRuntimeState state,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        DateTimeOffset nowUtc,
        IReadOnlyList<PlayerSummaryDto> fallbackTopPlayers,
        bool isRecovery = false)
    {
        RoomEvent evt = isRecovery
            ? new HostTokenRecoveredEvent(callerUserId, hostTokenHash)
            : new HostJoinedEvent(callerUserId, hostTokenHash);
        state.RecordAndApplyEvent(evt, nowUtc);
        state.HostConnectionIds.Add(connectionId);

        return state.BuildSyncSnapshot(
            callerPlayerSessionId: null,
            includeHostPlayback: true,
            nowUtc: nowUtc,
            fallbackTopPlayers: fallbackTopPlayers);
    }
}
