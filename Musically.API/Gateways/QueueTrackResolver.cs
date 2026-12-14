using Musically.API.Music;

namespace Musically.API.Gateways;

/// <summary>
/// Edge stateless playlist resolver fetching external music provider tracks outside grain turns.
/// </summary>
internal sealed class QueueTrackResolver(IMusicProviderRegistry? providerRegistry)
{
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
