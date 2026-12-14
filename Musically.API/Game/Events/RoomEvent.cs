namespace Musically.API.Game.Events;

/// <summary>
/// Discriminated union of all causal state-transition events recorded in a room's event log.
/// </summary>
public union RoomEvent(
    RoomCreatedEvent,
    HostJoinedEvent,
    HostTokenRecoveredEvent,
    DisplayTokenRotatedEvent,
    DisplayJoinedEvent,
    PlayerJoinedEvent,
    PlayerClaimedEvent,
    PlayerDisconnectedEvent,
    HostOrDisplayDisconnectedEvent,
    GameFinishedEvent,
    RoundStartedEvent,
    PlaybackStartedEvent,
    CharRevealedEvent,
    GuessRejectedEvent,
    PartSolvedEvent,
    PlaybackPausedEvent,
    PlaybackResumedEvent,
    PlaybackDriftAdjustedEvent,
    RoundCompletedEvent,
    ScoreboardRevealCompletedEvent,
    SummaryAutoAdvanceStartedEvent,
    SummaryAutoAdvanceResetEvent,
    RoomOptionsUpdatedEvent,
    ScoreAdjustedEvent,
    PlayerKickedEvent,
    RoundQueueUpdatedEvent,
    RoundPlaylistUpdatedEvent,
    QueueShrunkSummaryCompletedEvent);
