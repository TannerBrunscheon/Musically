using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.Tests.Infrastructure;

internal sealed class CancelAfterStartRoundStore(IRoundStore inner, CancellationTokenSource cts) : IRoundStore
{
    public Task<SelectedTrack> SelectNextTrackAsync(string roomCode, CancellationToken cancellationToken = default) =>
        inner.SelectNextTrackAsync(roomCode, cancellationToken);

    public async Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken = default)
    {
        SelectedTrack result = await inner.SelectNextTrackAsync(
            roomCode,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);
        // Simulate caller connection abort immediately after track lookup
        cts.Cancel();
        return result;
    }

    public async Task<StartedRoundRecord> StartRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default)
    {
        StartedRoundRecord result = await inner.StartRoundAsync(
            roomCode,
            hostUserId,
            hostToken,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);
        // Simulate caller connection abort immediately after DB commit
        cts.Cancel();
        return result;
    }

    public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default) =>
        inner.StartRoundForAutoAdvanceAsync(
            roomCode,
            hostUserId,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public Task UpdateRoundPlanConfigAsync(
        string roomCode,
        RoomRoundPlanSpec updatedPlan,
        CancellationToken cancellationToken = default) =>
        inner.UpdateRoundPlanConfigAsync(roomCode, updatedPlan, cancellationToken);

    public Task SyncRoundPlansAndTotalRoundsAsync(
        string roomCode,
        int totalRounds,
        IReadOnlyList<RoomRoundPlanSpec> plans,
        CancellationToken cancellationToken = default) =>
        inner.SyncRoundPlansAndTotalRoundsAsync(roomCode, totalRounds, plans, cancellationToken);

    public Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
        IReadOnlyCollection<Guid> trackIds,
        CancellationToken cancellationToken = default) =>
        inner.GetTracksByIdsAsync(trackIds, cancellationToken);

    public Task CompleteRoundAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset endedAtUtc,
        CompleteRoundPersistenceOptions? options = null,
        CancellationToken cancellationToken = default) =>
        inner.CompleteRoundAsync(roomCode, roundId, endedAtUtc, options, cancellationToken);
}
