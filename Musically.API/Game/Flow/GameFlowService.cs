using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Music;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Flow;

/// <summary>
/// [Layer 2] Pre-grain coordinator for round/song progression (persisted round start + music provider resolution)
/// and forwarding scoreboard/reveal transitions onto <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Flow)]
public sealed class GameFlowService(
    IGrainFactory grains,
    IRoundStore roundStore,
    IMusicProviderRegistry? providerRegistry = null)
{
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

    public Task NotifyStageRevealCompletedAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return grains.GetGrain<IRoomGrain>(RoomInputGuards.ValidateRoomCodeOrThrow(roomCode))
            .NotifyStageRevealCompletedAsync(displayToken);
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
            StartedRoundRecord started = await StartPersistedRoundAsync(
                normalizedCode,
                hostUserId,
                hostToken,
                allowAutoAdvance,
                prep,
                cancellationToken);
            SelectedTrack resolvedTrack = await ResolvePlaybackTrackAsync(started.Track);
            return (started, resolvedTrack);
        }
        catch
        {
            await grain.CancelStartingRoundAsync();
            throw;
        }
    }

    private Task<StartedRoundRecord> StartPersistedRoundAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        StartRoundPreparation prep,
        CancellationToken cancellationToken) =>
        allowAutoAdvance
            ? roundStore.StartRoundForAutoAdvanceAsync(
                roomCode,
                hostUserId,
                prep.NextRoundNumber,
                prep.NextGameRoundNumber,
                prep.NextSongNumber,
                maskedInitial: string.Empty,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                cancellationToken)
            : roundStore.StartRoundAsync(
                roomCode,
                hostUserId,
                hostToken!,
                prep.NextRoundNumber,
                prep.NextGameRoundNumber,
                prep.NextSongNumber,
                maskedInitial: string.Empty,
                prep.ProviderType,
                prep.AllowedTrackIds,
                prep.PreferredTrackId,
                cancellationToken);

    private async Task<SelectedTrack> ResolvePlaybackTrackAsync(SelectedTrack track)
    {
        if (providerRegistry is not null &&
            providerRegistry.TryGetProvider(track.ProviderType, out IMusicProvider? activeProvider))
        {
            ResolvePlaybackOutcome playbackOutcome = await activeProvider.ResolvePlaybackAsync(
                track,
                CancellationToken.None);

            return playbackOutcome switch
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
