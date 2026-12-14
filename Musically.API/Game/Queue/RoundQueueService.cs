using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Queue;

/// <summary>
/// [Layer 3] Manages host-only pre-materialized round queue inspection and unlocked song/playlist mutations,
/// fetching missing track metadata and resolving external playlists outside lock-free <see cref="IRoomGrain"/> turns.
/// </summary>
[EngineLayer(EngineTier.Feature, "Round queue & external playlist coordinator")]
public sealed class RoundQueueService(
    IGrainFactory grains,
    IRoundStore roundStore,
    IMusicProviderRegistry? providerRegistry = null)
{
    private readonly QueueTrackResolver _trackResolver = new(providerRegistry);

    public async Task<RoomQueueDto> GetUpcomingQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber: null, includePool: false, validatePoolTrackId: null, cancellationToken);
        return await grain.GetUpcomingQueueAsync(hostUserId, hostToken, prefetched);
    }

    public async Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracksAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query = null,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber, includePool: true, validatePoolTrackId: null, cancellationToken);
        return await grain.SearchRoundPlaylistTracksAsync(hostUserId, hostToken, gameRoundNumber, query, limit, prefetched);
    }

    public Task<RoomQueueDto> ReorderRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedUpcomingTrackIds);
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .ReorderRoundQueueAsync(hostUserId, hostToken, gameRoundNumber, orderedUpcomingTrackIds);
    }

    public async Task<RoomQueueDto> ReplaceQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber, includePool: false, replacementTrackId, cancellationToken);
        return await grain.ReplaceQueuedTrackAsync(hostUserId, hostToken, gameRoundNumber, songNumber, replacementTrackId, prefetched);
    }

    public async Task<RoomQueueDto> AddTrackToRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber, includePool: false, trackId, cancellationToken);
        return await grain.AddTrackToRoundQueueAsync(hostUserId, hostToken, gameRoundNumber, trackId, prefetched);
    }

    public Task<RoomQueueDto> RemoveQueuedTrackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        CancellationToken cancellationToken = default) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .RemoveQueuedTrackAsync(hostUserId, hostToken, gameRoundNumber, songNumber);

    public async Task<RoomQueueDto> SetRoundSongCountAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber, includePool: true, validatePoolTrackId: null, cancellationToken);
        return await grain.SetRoundSongCountAsync(hostUserId, hostToken, gameRoundNumber, targetSongCount, prefetched);
    }

    public async Task<RoomQueueDto> ShuffleRoundQueueAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        CancellationToken cancellationToken = default)
    {
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        IReadOnlyList<SelectedTrack>? prefetched = await FetchMissingTracksOutsideGrainAsync(
            grain, hostUserId, hostToken, gameRoundNumber, includePool: true, validatePoolTrackId: null, cancellationToken);
        return await grain.ShuffleRoundQueueAsync(hostUserId, hostToken, gameRoundNumber, prefetched);
    }

    public async Task<RoomQueueDto> UpdateRoundPlaylistAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string providerType,
        string? externalPlaylistId,
        string? playlistName,
        CancellationToken cancellationToken = default)
    {
        if (providerRegistry is null)
        {
            throw new InvalidOperationException("Music provider registry is not available for playlist switching.");
        }

        IRoomGrain grain = grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode));
        string normalizedProvider = providerRegistry.NormalizeProviderType(providerType);
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId) ? null : externalPlaylistId.Trim();
        string? normalizedPlaylistName = string.IsNullOrWhiteSpace(playlistName)
            ? (string.Equals(normalizedProvider, "local", StringComparison.OrdinalIgnoreCase) ? "Built-in Demo Pack" : null)
            : playlistName.Trim();

        await grain.EnsureHostAndUnstartedRoundAsync(hostUserId, hostToken, gameRoundNumber);

        // External Spotify HTTP or playlist catalog resolution executes strictly outside the grain turn.
        (IReadOnlyList<ResolvedMusicTrack> resolvedList, Guid[] distinctIds) = await _trackResolver.ResolvePlaylistAsync(
            hostUserId,
            gameRoundNumber,
            normalizedProvider,
            normalizedPlaylistId,
            cancellationToken);

        return await grain.CommitUpdatedRoundPlaylistAsync(new CommitUpdatedPlaylistRequest(
            hostUserId,
            hostToken,
            gameRoundNumber,
            normalizedProvider,
            normalizedPlaylistId,
            normalizedPlaylistName,
            resolvedList,
            distinctIds));
    }

    private async Task<IReadOnlyList<SelectedTrack>?> FetchMissingTracksOutsideGrainAsync(
        IRoomGrain grain,
        Guid hostUserId,
        string hostToken,
        int? gameRoundNumber,
        bool includePool,
        Guid? validatePoolTrackId,
        CancellationToken cancellationToken)
    {
        Guid[] missingIds = await grain.GetMissingQueueTrackIdsAsync(
            hostUserId,
            hostToken,
            gameRoundNumber,
            includePool,
            validatePoolTrackId);

        if (missingIds.Length == 0)
        {
            return null;
        }

        IReadOnlyList<SelectedTrack> fetched = await roundStore.GetTracksByIdsAsync(missingIds, cancellationToken);
        return fetched.Count == 0 ? null : fetched;
    }
}
