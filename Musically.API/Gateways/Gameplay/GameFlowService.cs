using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Grains;
using Musically.API.Game.Shared;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Gateways;

/// <summary>
/// Edge coordinator for round/song progression (track selection + music provider resolution)
/// and forwarding scoreboard/reveal transitions onto <see cref="IRoomGrain"/>.
/// </summary>
public sealed class GameFlowService(
    IGrainFactory grains,
    IRoundStore roundStore,
    IMusicProviderRegistry? providerRegistry = null,
    ActiveRoomRegistry? activeRooms = null)
{
    public async Task FinishGameAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (activeRooms is not null && !activeRooms.IsActive(normalizedCode))
        {
            throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
        }

        await grains.GetGrain<IRoomGrain>(normalizedCode).FinishGameAsync(hostUserId, hostToken, allowAutoAdvance: false);
    }

    public Task StartNextRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(hostToken))
        {
            throw new InvalidOperationException("Host token is required.");
        }

        return StartNextRoundCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);
    }

    public Task StartNextSongAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        StartNextRoundAsync(roomCode, hostUserId, hostToken, cancellationToken);

    internal Task StartNextRoundAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        CancellationToken cancellationToken = default) =>
        StartNextRoundCoreAsync(roomCode, hostUserId, hostToken: null, allowAutoAdvance: true, cancellationToken);

    public Task CompleteScoreboardRevealAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .CompleteScoreboardRevealAsync(hostUserId, hostToken);
    }

    public Task SetStageJoinQrOverlayAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        bool showJoinQrOverlay,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .SetStageJoinQrOverlayAsync(hostUserId, hostToken, showJoinQrOverlay);
    }

    public Task<RoomScoreboardsDto> GetRoomScoreboardsAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .GetRoomScoreboardsAsync();
    }

    internal async Task ExecutePreparedAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        StartRoundPreparation prep,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(normalizedCode);
        (StartedRoundRecord started, SelectedTrack resolvedTrack) =
            await StartAndResolveOutsideGrainAsync(grain, normalizedCode, hostUserId, hostToken: null, allowAutoAdvance: true, prep, cancellationToken);

        await grain.CommitStartedRoundAsync(hostUserId, hostToken: null, started, resolvedTrack, prep);
    }

    private async Task StartNextRoundCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        IRoomGrain grain = grains.GetGrain<IRoomGrain>(normalizedCode);

        StartRoundPreparation prep = await grain.PrepareStartNextRoundAsync(hostUserId, hostToken, allowAutoAdvance);
        (StartedRoundRecord started, SelectedTrack resolvedTrack) =
            await StartAndResolveOutsideGrainAsync(grain, normalizedCode, hostUserId, hostToken, allowAutoAdvance, prep, cancellationToken);

        await grain.CommitStartedRoundAsync(hostUserId, hostToken, started, resolvedTrack, prep);
    }

    private async Task<(StartedRoundRecord Started, SelectedTrack ResolvedTrack)> StartAndResolveOutsideGrainAsync(
        IRoomGrain grain,
        string normalizedCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        StartRoundPreparation prep,
        CancellationToken cancellationToken)
    {
        try
        {
            SelectedTrack selected = await roundStore.SelectNextTrackAsync(
                normalizedCode,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                cancellationToken);

            StartedRoundRecord started = new(
                Guid.NewGuid(),
                normalizedCode,
                prep.NextRoundNumber,
                TotalRounds: 1,
                RandomNumberGenerator.GetInt32(1, int.MaxValue),
                MaskedInitial: string.Empty,
                selected,
                prep.NextGameRoundNumber,
                prep.NextSongNumber);

            SelectedTrack resolvedTrack = await ResolvePlaybackTrackAsync(selected);
            return (started, resolvedTrack);
        }
        catch
        {
            try
            {
                await grain.CancelStartingRoundAsync(prep.StartGeneration);
            }
            catch
            {
                // Ignore secondary cleanup failure if room grain deactivated.
            }

            _ = hostUserId;
            _ = hostToken;
            _ = allowAutoAdvance;
            throw;
        }
    }

    private async Task<SelectedTrack> ResolvePlaybackTrackAsync(SelectedTrack track)
    {
        if (providerRegistry is not null &&
            providerRegistry.TryGetProvider(track.ProviderType, out IMusicProvider? activeProvider))
        {
            ResolvePlaybackOutcome outcome = await activeProvider.ResolvePlaybackAsync(track);
            return outcome switch
            {
                PlaybackResolutionSuccess success => track with
                {
                    ProviderType = success.Playback.ProviderType,
                    PlaybackUri = success.Playback.PlaybackUri,
                    StartOffsetMs = success.Playback.StartOffsetMs,
                    DurationMs = success.Playback.DurationMs
                },
                PlaybackUnavailable unavailable => throw new InvalidOperationException(unavailable.Reason)
            };
        }

        return track;
    }
}
