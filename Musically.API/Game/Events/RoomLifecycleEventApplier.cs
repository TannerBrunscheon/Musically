using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure lifecycle-event appliers (create, join, recover, disconnect, finish) for <see cref="RoomEventReducer"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomLifecycleEventApplier
{
    public static void ApplyRoomCreated(RoomRuntimeState state, RoomCreatedEvent evt)
    {
        state.HostUserId = evt.HostUserId;
        state.HostTokenHash = evt.HostTokenHash;
        state.SongsPerRound = Math.Max(1, evt.SongsPerRound);
        state.ScoringMode = evt.ScoringMode;
        state.DisplayToken = evt.DisplayToken;
        state.DisplayTokenHash = evt.DisplayTokenHash;
        state.ProviderType = string.IsNullOrWhiteSpace(evt.ProviderType) ? "local" : evt.ProviderType;
        state.ExternalPlaylistId = evt.ExternalPlaylistId;
        state.PlaylistTrackIds = evt.PlaylistTrackIds;
        state.AutoAdvanceEnabled = evt.AutoAdvanceEnabled;
        state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(evt.SummaryDurationMs);
        state.EndSongEarlyEnabled = evt.EndSongEarlyEnabled;
        state.ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(evt.ScoreboardRevealIntervalMs);

        if (state.RoundPlans.Count == 0 && evt.RoundPlans is { Count: > 0 })
        {
            foreach (RoomRoundPlanSpec spec in evt.RoundPlans.OrderBy(p => p.GameRoundNumber))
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

        if (evt.InitialTracks is { Count: > 0 })
        {
            foreach (SelectedTrack track in evt.InitialTracks)
            {
                state.TrackMetadataById[track.TrackId] = track;
            }
        }
    }

    public static void ApplyHostJoined(RoomRuntimeState state, RoomEventEnvelope env, HostJoinedEvent evt)
    {
        state.HostUserId = evt.HostUserId;
        state.HostTokenHash = evt.HostTokenHash;
        state.HostDisconnectedAtUtc = null;
        state.LastHostConnectionLostUtc = null;
        if (state.IsPlaying)
        {
            state.LastHostHeartbeatUtc = env.OccurredAtUtc;
        }
    }

    public static void ApplyHostTokenRecovered(RoomRuntimeState state, RoomEventEnvelope env, HostTokenRecoveredEvent evt)
    {
        state.HostUserId = evt.HostUserId;
        state.HostTokenHash = evt.NewHostTokenHash;
        state.HostDisconnectedAtUtc = null;
        state.LastHostConnectionLostUtc = null;
        if (state.IsPlaying)
        {
            state.LastHostHeartbeatUtc = env.OccurredAtUtc;
        }
    }

    public static void ApplyDisplayTokenRotated(RoomRuntimeState state, DisplayTokenRotatedEvent evt)
    {
        state.DisplayToken = evt.PlainDisplayToken;
        state.DisplayTokenHash = evt.DisplayTokenHash;
    }

    public static void ApplyDisplayJoined(RoomRuntimeState state, RoomEventEnvelope env, DisplayJoinedEvent evt)
    {
        _ = state;
        _ = env;
        _ = evt;
    }

    public static void ApplyPlayerJoined(RoomRuntimeState state, RoomEventEnvelope env, PlayerJoinedEvent evt)
    {
        if (!state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            state.PlayersBySessionId[evt.PlayerSessionId] = new RoomPlayerState
            {
                PlayerSessionId = evt.PlayerSessionId,
                PublicPlayerId = evt.PublicPlayerId,
                UserId = evt.UserId,
                DisplayName = evt.DisplayName,
                TotalScore = evt.InitialTotalScore,
                IsConnected = true,
                LastSeenUtc = env.OccurredAtUtc
            };
            return;
        }

        player.DisplayName = evt.DisplayName;
        player.UserId ??= evt.UserId;
        player.TotalScore = Math.Max(player.TotalScore, evt.InitialTotalScore);
        player.IsConnected = true;
        player.LastSeenUtc = env.OccurredAtUtc;
    }

    public static void ApplyPlayerClaimed(RoomRuntimeState state, PlayerClaimedEvent evt)
    {
        if (state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            player.UserId ??= evt.UserId;
        }
    }

    public static void ApplyPlayerDisconnected(RoomRuntimeState state, RoomEventEnvelope env, PlayerDisconnectedEvent evt)
    {
        if (state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            player.IsConnected = false;
            player.LastSeenUtc = env.OccurredAtUtc;
        }
    }

    public static void ApplyHostOrDisplayDisconnected(
        RoomRuntimeState state,
        RoomEventEnvelope env,
        HostOrDisplayDisconnectedEvent evt)
    {
        if (evt.IsHost && evt.LostLastHostConnection)
        {
            state.LastHostConnectionLostUtc ??= env.OccurredAtUtc;
        }

        if (evt.IsHost && evt.EnteredPlayingGrace && state.IsPlaying)
        {
            state.HostDisconnectedAtUtc ??= env.OccurredAtUtc;
        }
    }

    public static void ApplyGameFinished(RoomRuntimeState state, GameFinishedEvent evt)
    {
        _ = evt;
        if (state.SongsPlayed > 0 && state.CurrentGameRoundNumber > 0)
        {
            state.FinalizeRoundScores(state.CurrentGameRoundNumber, markCompleted: true);
        }

        state.FinishGame();
        RoomRoundConfig? summarySong = state.SongsPlayed > 0 ? state.CurrentRound : null;
        (SummaryDetailsDto summaryDetails, _) = state.BuildDualScoreboards(SummaryKind.Game, RoomStatus.Finished, summarySong);
        state.LastSummaryDetails = summaryDetails;
    }
}
