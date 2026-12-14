using Musically.API.Game.Engine;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Playback;

/// <summary>
/// [Layer 3] Lock-free playback control gateway routing host playback actions onto <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed class PlaybackCoordinator(IGrainFactory grains)
{
    public Task ConfirmPlaybackStartedAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .ConfirmPlaybackStartedAsync(hostUserId, hostToken, roundId);
    }

    public Task PausePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .PausePlaybackAsync(hostUserId, hostToken, roundId);
    }

    public Task SkipCurrentSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SkipCurrentSongAsync(hostUserId, hostToken, roundId);
    }

    public Task SyncPlaybackTimeAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SyncPlaybackTimeAsync(hostUserId, hostToken, roundId, audioCurrentTimeMs);
    }

    public Task ResumePlaybackAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid roundId,
        int audioCurrentTimeMs,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .ResumePlaybackAsync(hostUserId, hostToken, roundId, audioCurrentTimeMs);
    }
}
