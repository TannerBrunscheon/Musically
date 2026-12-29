using Musically.API.Game;
using Musically.API.Game.Events;

namespace Musically.API.Persistence.Projectors;

/// <summary>
/// Event envelope paired with optional post-apply relational score/plan metadata for batched SQL projection.
/// </summary>
public sealed record ProjectedRoomEventItem(
    RoomEventEnvelope Envelope,
    RoomRelationalProjection? Projection = null);

/// <summary>
/// Projects ordered causal <see cref="RoomEventEnvelope"/> batches onto relational persistence stores.
/// </summary>
public interface IRoomEventRelationalProjector
{
    Task ProjectEventsAsync(
        IReadOnlyList<ProjectedRoomEventItem> items,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Storage-specific projection primitives paired with role-segregated stores inside <see cref="RoomEventRelationalProjector"/>.
/// </summary>
public interface IRoomEventProjectorBackend
{
    Task ProjectStartedRoundAsync(
        RoomEventEnvelope envelope,
        RoundStartedEvent evt,
        CancellationToken cancellationToken = default);

    Task ProjectPlaybackStartedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default);

    Task ProjectPartSolvedBatchAsync(
        IReadOnlyList<ProjectedRoomEventItem> solves,
        CancellationToken cancellationToken = default);

    Task ProjectHostTokenRecoveredAsync(
        string roomCode,
        string newHostTokenHash,
        CancellationToken cancellationToken = default);

    Task ProjectRoomStatusAsync(
        string roomCode,
        Contracts.RoomStatus status,
        CancellationToken cancellationToken = default);

    Task ProjectPlayerJoinedAsync(
        string roomCode,
        PlayerJoinedEvent evt,
        CancellationToken cancellationToken = default);

    Task ProjectPlayerClaimedAsync(
        string roomCode,
        PlayerClaimedEvent evt,
        CancellationToken cancellationToken = default);
}
