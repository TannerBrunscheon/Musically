using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Musically.API.Contracts;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Engine;

/// <summary>
/// Process-local authoritative registry of active <see cref="RoomRuntimeState"/> instances and SignalR connection bindings.
/// Shared by all engine collaborators so room state and connection tracking have one source of truth.
/// </summary>
public sealed class RoomRegistry : IDisposable
{
    private readonly ConnectionBindingRegistry _connectionBindings;

    public ConcurrentDictionary<string, RoomRuntimeState> Rooms { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, ConnectionBinding> Connections => _connectionBindings.Connections;
    public string OwnerInstanceId { get; }
    internal IRoomEventSink? EventSink { get; }

    [ActivatorUtilitiesConstructor]
    public RoomRegistry(
        IRoomEventSink? eventSink = null,
        ConnectionBindingRegistry? connectionBindings = null)
        : this(ownerInstanceId: null, eventSink, connectionBindings)
    {
    }

    public RoomRegistry(
        string? ownerInstanceId,
        IRoomEventSink? eventSink = null,
        ConnectionBindingRegistry? connectionBindings = null)
    {
        OwnerInstanceId = string.IsNullOrWhiteSpace(ownerInstanceId)
            ? ResolveOwnerInstanceId()
            : ownerInstanceId.Trim();
        EventSink = eventSink;
        _connectionBindings = connectionBindings ?? new ConnectionBindingRegistry();
    }

    public static string ResolveOwnerInstanceId() =>
        Environment.GetEnvironmentVariable("RAILWAY_REPLICA_ID") is { Length: > 0 } replicaId
            ? replicaId
            : Environment.MachineName;

    public bool TryGetRoom(string roomCode, out RoomRuntimeState? state)
    {
        string normalized = GameGroupNames.NormalizeRoomCode(roomCode);
        return Rooms.TryGetValue(normalized, out state);
    }

    public RoomRuntimeState RequireRoom(string roomCode)
    {
        string normalized = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return Rooms.TryGetValue(normalized, out RoomRuntimeState? state)
            ? state
            : throw new InvalidOperationException($"Room '{normalized}' was not found.");
    }

    public RoomRuntimeState GetOrCreateRoomFromSnapshot(
        RoomSyncSnapshotDto snapshot,
        Guid hostUserId,
        string hostTokenHash,
        RoomMusicSourceMetadata? musicSource = null) =>
        Rooms.GetOrAdd(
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
                    CurrentRoundNumber = snapshot.RoundNumber,
                    CurrentGameRoundNumber = snapshot.GameRoundNumber,
                    CurrentSongNumber = snapshot.SongNumber
                };
                created.HydrateRecoveredStatus(snapshot.Status);
                HydrateRoundPlansUnderLock(created, musicSource?.RoundPlans);
                created.AttachEventSink(EventSink);
                return created;
            });

    public static void ApplyMusicSourceIfMissingUnderLock(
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

    public static void HydrateRoundPlansUnderLock(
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

    public static void SyncRoundPlanProgressFromRecoveryUnderLock(RoomRuntimeState state)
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

    public RoomSyncSnapshotDto BindJoinedHostUnderLock(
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

        _connectionBindings.Set(connectionId, new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null));
        return state.BuildSyncSnapshot(
            callerPlayerSessionId: null,
            includeHostPlayback: true,
            nowUtc: nowUtc,
            fallbackTopPlayers: fallbackTopPlayers);
    }

    public bool IsSameBinding(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId) =>
        _connectionBindings.IsSameBinding(connectionId, targetRoomCode, role, playerSessionId);

    public void Dispose()
    {
        foreach (RoomRuntimeState state in Rooms.Values)
        {
            state.Dispose();
        }
    }
}
