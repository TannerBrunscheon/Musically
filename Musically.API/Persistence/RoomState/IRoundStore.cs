using Musically.API.Game;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.RoomState;

public interface IRoundStore
{
    Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        CancellationToken cancellationToken = default);

    Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken = default);

    Task<StartedRoundRecord> StartRoundAsync(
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
        CancellationToken cancellationToken = default);

    Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default);

    Task UpdateRoundPlanConfigAsync(
        string roomCode,
        RoomRoundPlanSpec updatedPlan,
        CancellationToken cancellationToken = default);

    Task SyncRoundPlansAndTotalRoundsAsync(
        string roomCode,
        int totalRounds,
        IReadOnlyList<RoomRoundPlanSpec> plans,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
        IReadOnlyCollection<Guid> trackIds,
        CancellationToken cancellationToken = default);

    Task CompleteRoundAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset endedAtUtc,
        CompleteRoundPersistenceOptions? options = null,
        CancellationToken cancellationToken = default);
}
