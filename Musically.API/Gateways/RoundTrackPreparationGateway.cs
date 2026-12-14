using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Gateways;

/// <summary>
/// Edge gateway implementing <see cref="IRoundTrackPreparationGateway"/> so off-turn grain auto-advance resolves tracks outside Layer 3.
/// </summary>
public sealed class RoundTrackPreparationGateway(
    IRoundStore roundStore,
    IMusicProviderRegistry? providerRegistry = null) : IRoundTrackPreparationGateway
{
    public async Task<(SelectedTrack Selected, SelectedTrack Resolved)> PrepareNextTrackAsync(
        string roomCode,
        StartRoundPreparation prep,
        CancellationToken cancellationToken = default)
    {
        SelectedTrack selected = await roundStore.SelectNextTrackAsync(
            roomCode,
            prep.ProviderType,
            prep.AllowedTrackIds,
            prep.PreferredTrackId,
            cancellationToken);

        SelectedTrack resolved = selected;
        if (providerRegistry is not null &&
            providerRegistry.TryGetProvider(resolved.ProviderType, out IMusicProvider? activeProvider))
        {
            ResolvePlaybackOutcome outcome = await activeProvider.ResolvePlaybackAsync(resolved, cancellationToken);
            resolved = outcome switch
            {
                PlaybackResolutionSuccess success => resolved with
                {
                    ProviderType = success.Playback.ProviderType,
                    PlaybackUri = success.Playback.PlaybackUri,
                    StartOffsetMs = success.Playback.StartOffsetMs,
                    DurationMs = success.Playback.DurationMs
                },
                PlaybackUnavailable unavailable => throw new InvalidOperationException(unavailable.Reason)
            };
        }

        return (selected, resolved);
    }
}
