using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Gateways;

/// <summary>
/// Materialized multi-round playlist plan built during room creation outside grain turns.
/// </summary>
internal sealed record BuiltRoomPlanResult(
    string NormalizedDefaultProvider,
    string? NormalizedDefaultPlaylistId,
    IReadOnlyList<Guid>? PrimaryPlaylistTrackIds,
    CreateRoomHierarchyOptions HierarchyOptions,
    IReadOnlyList<RoomRoundPlanState> RoundPlanStates,
    IReadOnlyList<SelectedTrack>? AllResolvedSelectedTracks);

/// <summary>
/// Pre-grain room creation planner resolving initial playlists and tracks before activating a grain.
/// </summary>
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
        Dictionary<Guid, SelectedTrack> allSelectedById = [];
        IReadOnlyList<Guid>? primaryPlaylistTrackIds = null;

        for (int roundNum = 1; roundNum <= clampedRounds; roundNum++)
        {
            configByRound.TryGetValue(roundNum, out RoundConfigInputDto? roundCfg);
            string roundProvider = roundCfg is not null && !string.IsNullOrWhiteSpace(roundCfg.ProviderType)
                ? (providerRegistry?.NormalizeProviderType(roundCfg.ProviderType) ?? roundCfg.ProviderType.Trim().ToLowerInvariant())
                : normalizedDefaultProvider;
            string? roundPlaylistId = roundCfg is not null
                ? (string.IsNullOrWhiteSpace(roundCfg.ExternalPlaylistId) ? normalizedDefaultPlaylistId : roundCfg.ExternalPlaylistId.Trim())
                : normalizedDefaultPlaylistId;
            string? roundPlaylistName = !string.IsNullOrWhiteSpace(roundCfg?.PlaylistName)
                ? roundCfg.PlaylistName.Trim()
                : null;
            int configuredSongs = roundCfg?.SongsPerRound.HasValue == true
                ? RoomDomainRules.ClampSongsPerRound(roundCfg.SongsPerRound.Value)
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
                    IMusicProvider activeProvider = providerRegistry.GetRequiredProvider(roundProvider);
                    ResolvePlaylistOutcome playlistOutcome = await activeProvider.ResolvePlaylistTracksAsync(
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
                    resolvedCache[cacheKey] = resolvedList;
                }

                Guid[] distinctPool = resolvedList.Select(t => t.TrackId).Distinct().ToArray();
                if (distinctPool.Length == 0)
                {
                    throw new InvalidOperationException($"No playable tracks were found for Round {roundNum}.");
                }

                foreach (ResolvedMusicTrack resolvedTrack in resolvedList)
                {
                    allSelectedById.TryAdd(resolvedTrack.TrackId, resolvedTrack.ToSelectedTrack());
                }

                roundTrackIds = distinctPool;
                if (roundNum == 1)
                {
                    primaryPlaylistTrackIds = distinctPool;
                }

                effectiveSongs = Math.Min(configuredSongs, distinctPool.Length);
                isCapped = distinctPool.Length < configuredSongs;
                roundQueuedIds = RoomQueuePlanner.MaterializeRoundQueue(distinctPool, effectiveSongs, usedAcrossRounds);
                foreach (Guid chosen in roundQueuedIds)
                {
                    usedAcrossRounds.Add(chosen);
                }
            }

            if (roundNum == 1 &&
                string.Equals(roundProvider, "spotify", StringComparison.OrdinalIgnoreCase) &&
                providerRegistry is null)
            {
                throw new InvalidOperationException("Music provider registry is not available.");
            }

            if (string.IsNullOrWhiteSpace(roundPlaylistName) &&
                string.Equals(roundProvider, "local", StringComparison.OrdinalIgnoreCase))
            {
                roundPlaylistName = "Built-in Demo Pack";
            }

            RoomRoundPlanSpec spec = new(
                roundNum,
                roundProvider,
                roundPlaylistId,
                roundPlaylistName,
                configuredSongs,
                effectiveSongs,
                isCapped,
                roundTrackIds,
                roundQueuedIds,
                roundCfg?.IsThemeRound ?? false,
                string.IsNullOrWhiteSpace(roundCfg?.SecretThemeAnswer) ? null : roundCfg.SecretThemeAnswer.Trim(),
                roundCfg?.ThemeRevealTimingOverride,
                roundCfg?.ThemeRewardTypeOverride,
                roundCfg?.SongDurationSecondsOverride is int overrideSec
                    ? RoomOptionsNormalizer.ClampSongDurationSeconds(overrideSec)
                    : null);
            roundPlanSpecs.Add(spec);
            roundPlanStates.Add(RoomRoundPlanState.FromSpec(spec));
        }

        IReadOnlyList<SelectedTrack>? allResolvedSelectedTracks = allSelectedById.Count > 0
            ? allSelectedById.Values.ToArray()
            : null;

        CreateRoomHierarchyOptions hierarchyOptions = new(
            SongsPerRound: clampedSongsPerRound,
            ScoringMode: scoringMode,
            RoundPlans: roundPlanSpecs,
            EndSongEarlyEnabled: endSongEarlyEnabled,
            AutoAdvanceEnabled: autoAdvance,
            SummaryDurationMs: clampedSummaryDurationMs,
            ScoreboardRevealIntervalMs: validatedRevealIntervalMs,
            ResolvedTracks: allResolvedSelectedTracks);

        return new BuiltRoomPlanResult(
            normalizedDefaultProvider,
            normalizedDefaultPlaylistId,
            primaryPlaylistTrackIds,
            hierarchyOptions,
            roundPlanStates,
            allResolvedSelectedTracks);
    }
}
