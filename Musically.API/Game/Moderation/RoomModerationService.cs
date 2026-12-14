using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Moderation;

/// <summary>
/// [Layer 3] Manages host-only player moderation (searchable roster, per-round public-ID score adjustments, and kicks)
/// via lock-free <see cref="IRoomGrain"/> turns.
/// </summary>
[EngineLayer(EngineTier.Feature, "Host moderation coordinator")]
public sealed class RoomModerationService(IGrainFactory grains)
{
    public Task<ModerationRosterPageDto> GetModerationRosterAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetModerationRosterAsync(hostUserId, hostToken, search, page, pageSize);

    public Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (deltaPoints == 0)
        {
            throw new ArgumentException("Score adjustment delta must be non-zero.", nameof(deltaPoints));
        }

        if (deltaPoints is < -100_000 or > 100_000)
        {
            throw new ArgumentException("Score adjustment delta must be between -100,000 and +100,000.", nameof(deltaPoints));
        }

        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .AdjustPlayerScoreAsync(hostUserId, hostToken, playerId, gameRoundNumber, deltaPoints, reason);
    }

    public Task KickPlayerAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        string? reason = null,
        CancellationToken cancellationToken = default) =>
        grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .KickPlayerAsync(hostUserId, hostToken, playerId, reason);
}
