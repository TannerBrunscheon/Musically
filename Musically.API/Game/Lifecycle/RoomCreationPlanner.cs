using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// [Layer 1] Materialized multi-round playlist plan built during room creation outside grain turns.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
internal sealed record BuiltRoomPlanResult(
    string NormalizedDefaultProvider,
    string? NormalizedDefaultPlaylistId,
    IReadOnlyList<Guid>? PrimaryPlaylistTrackIds,
    CreateRoomHierarchyOptions HierarchyOptions,
    IReadOnlyList<RoomRoundPlanState> RoundPlanStates,
    IReadOnlyList<SelectedTrack>? AllResolvedSelectedTracks);

/// <summary>
/// [Layer 1] Pre-grain room creation planner resolving initial playlists and tracks before activating a grain.
/// </summary>
[EngineLayer(EngineTier.Lifecycle, "Pre-grain room creation playlist planner")]
internal static class RoomCreationPlanner
{
    public static async Task<BuiltRoomPlanResult> BuildAsync(
        IMusicProviderRegistry? providerRegistry,
        Guid hostUserId,
        int clampedRounds,
        int clampedSongsPerRound,
        int clampedSummaryDurationMs,
        int validatedRevealIntervalMs,
        bool autoAdvance,
        bool endSongEarlyEnabled,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode,
        CancellationToken cancellationToken)
    {
        string normalizedDefaultProvider = providerRegistry?.NormalizeProviderType(providerType)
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
                ? (providerRegistry?.NormalizeProviderType(roundCfg.ProviderType)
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

            if (providerRegistry is not null)
            {
                string cacheKey = $"{roundProvider}:{roundPlaylistId ?? string.Empty}";
                if (!resolvedCache.TryGetValue(cacheKey, out IReadOnlyList<ResolvedMusicTrack>? resolvedList))
                {
                    IMusicProvider provider = providerRegistry.GetRequiredProvider(roundProvider);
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

        return new BuiltRoomPlanResult(
            normalizedDefaultProvider,
            normalizedDefaultPlaylistId,
            primaryPlaylistTrackIds,
            hierarchyOptions,
            roundPlanStates,
            allResolvedSelectedTracks);
    }

    public static RoomRuntimeState CreateRuntimeState(
        string roomCode,
        Guid hostUserId,
        string sanitizedHostName,
        string hostTokenHash,
        int clampedRounds,
        int clampedSongsPerRound,
        ScoringMode scoringMode,
        string displayToken,
        string displayTokenHash,
        bool autoAdvance,
        int clampedSummaryDurationMs,
        bool endSongEarlyEnabled,
        int validatedRevealIntervalMs,
        BuiltRoomPlanResult plan,
        DateTimeOffset? createdAtUtc = null,
        IRoomEventSink? eventSink = null)
    {
        DateTimeOffset timestampUtc = createdAtUtc ?? DateTimeOffset.UtcNow;
        RoomRuntimeState state = new(
            roomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            timestampUtc);

        state.AttachEventSink(eventSink);

        RoomCreatedEvent createdEvent = new(
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            displayToken,
            displayTokenHash,
            plan.NormalizedDefaultProvider,
            plan.NormalizedDefaultPlaylistId,
            plan.PrimaryPlaylistTrackIds,
            autoAdvance,
            clampedSummaryDurationMs,
            endSongEarlyEnabled,
            validatedRevealIntervalMs,
            plan.RoundPlanStates.Select(p => p.ToSpec()).ToArray(),
            plan.AllResolvedSelectedTracks);

        state.RecordAndApplyEvent(createdEvent, timestampUtc);
        return state;
    }

    public static RoomRuntimeState CreateRuntimeState(
        InitializeCreatedRoomRequest request,
        IRoomEventSink? eventSink = null)
    {
        RoomRuntimeState state = new(
            request.RoomCode,
            request.HostUserId,
            request.SanitizedHostName,
            request.HostTokenHash,
            request.ClampedRounds,
            request.ClampedSongsPerRound,
            request.ScoringMode,
            request.CreatedAtUtc);

        state.AttachEventSink(eventSink);

        RoomCreatedEvent createdEvent = new(
            request.HostUserId,
            request.SanitizedHostName,
            request.HostTokenHash,
            request.ClampedRounds,
            request.ClampedSongsPerRound,
            request.ScoringMode,
            request.DisplayToken,
            request.DisplayTokenHash,
            request.NormalizedDefaultProvider,
            request.NormalizedDefaultPlaylistId,
            request.PrimaryPlaylistTrackIds,
            request.AutoAdvance,
            request.ClampedSummaryDurationMs,
            request.EndSongEarlyEnabled,
            request.ValidatedRevealIntervalMs,
            request.RoundPlans,
            request.AllResolvedSelectedTracks);

        state.RecordAndApplyEvent(createdEvent, request.CreatedAtUtc);
        return state;
    }
}
