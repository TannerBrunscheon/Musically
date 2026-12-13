using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Queue;

internal sealed class QueueTrackResolver(
    IRoundStore roundStore,
    IMusicProviderRegistry? providerRegistry)
{
    public async Task HydrateMissingTrackMetadataAsync(
        RoomRuntimeState state,
        IReadOnlyCollection<Guid> missingIds,
        CancellationToken cancellationToken)
    {
        if (missingIds.Count == 0)
        {
            return;
        }

        IReadOnlyList<SelectedTrack> fetched = await roundStore.GetTracksByIdsAsync(missingIds, cancellationToken);
        if (fetched.Count == 0)
        {
            return;
        }

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        foreach (SelectedTrack track in fetched)
        {
            state.TrackMetadataById[track.TrackId] = track;
        }
    }

    public static IReadOnlyList<PlaylistTrackOptionDto> SearchPoolMatches(
        RoomRuntimeState state,
        RoomRoundPlanState plan,
        List<Guid> poolIds,
        string trimmedQuery,
        int clampedLimit)
    {
        HashSet<Guid> queuedSet = [.. plan.QueuedTrackIds];
        List<PlaylistTrackOptionDto> matches = [];

        foreach (Guid trackId in poolIds)
        {
            if (queuedSet.Contains(trackId) || !state.TrackMetadataById.TryGetValue(trackId, out SelectedTrack? track))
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

    public async Task<(IReadOnlyList<ResolvedMusicTrack> Tracks, Guid[] DistinctIds)> ResolvePlaylistAsync(
        Guid hostUserId,
        int gameRoundNumber,
        string normalizedProvider,
        string? normalizedPlaylistId,
        CancellationToken cancellationToken)
    {
        if (providerRegistry is null)
        {
            throw new InvalidOperationException("Music provider registry is not available for playlist switching.");
        }

        IMusicProvider provider = providerRegistry.GetRequiredProvider(normalizedProvider);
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

        return (resolvedList, distinctIds);
    }
}
