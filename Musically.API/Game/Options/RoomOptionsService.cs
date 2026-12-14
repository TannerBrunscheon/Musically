using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Options;

/// <summary>
/// [Layer 3] Manages host-only live room option updates and auto-advance toggles via lock-free <see cref="IRoomGrain"/> turns.
/// </summary>
[EngineLayer(EngineTier.Feature, "Room options coordinator")]
public sealed class RoomOptionsService(IGrainFactory grains)
{
    public async Task SetAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool enabled,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        CancellationToken cancellationToken = default) =>
        _ = await UpdateRoomOptionsAsync(
            roomCode,
            hostUserId,
            hostToken,
            new UpdateRoomOptionsInputDto(
                AutoAdvanceEnabled: enabled,
                SummaryDurationMs: summaryDurationMs),
            cancellationToken);

    public Task<RoomOptionsDto> UpdateRoomOptionsAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        UpdateRoomOptionsInputDto options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ScoreboardRevealIntervalMs.HasValue)
        {
            _ = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs.Value);
        }

        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(normalizedCode)
            .UpdateRoomOptionsAsync(hostUserId, hostToken, options);
    }
}
