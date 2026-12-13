using Musically.API.Persistence.RoomState;

namespace Musically.API.Music;

/// <summary>
/// Pluggable backend music provider abstraction decoupled from SignalR hubs and the room tick loop.
/// </summary>
public interface IMusicProvider
{
    string ProviderType { get; }
    string DisplayName { get; }
    bool RequiresUserConnection { get; }
    bool IsConfigured { get; }

    Task<bool> IsConnectedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(!RequiresUserConnection);

    Task<ResolvePlaylistOutcome> ResolvePlaylistTracksAsync(
        Guid hostUserId,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default);

    Task<ResolvePlaybackOutcome> ResolvePlaybackAsync(
        SelectedTrack track,
        CancellationToken cancellationToken = default);
}
