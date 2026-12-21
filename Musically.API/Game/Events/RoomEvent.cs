using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Discriminated union of all causal state-transition events recorded in a room's event log.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Causal domain event discriminated union")]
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
    PlayerPassedEvent,
    PlaybackPausedEvent,
    PlaybackResumedEvent,
    PlaybackDriftAdjustedEvent,
    RoundCompletedEvent,
    ScoreboardRevealStepAdvancedEvent,
    ScoreboardRevealCompletedEvent,
    SummaryAutoAdvanceStartedEvent,
    SummaryAutoAdvanceResetEvent,
    RoomOptionsUpdatedEvent,
    ScoreAdjustedEvent,
    PlayerKickedEvent,
    RoundQueueUpdatedEvent,
    RoundPlaylistUpdatedEvent,
    QueueShrunkSummaryCompletedEvent,
    RoundPlanAddedEvent,
    RoundPlanRemovedEvent,
    StageJoinQrOverlaySetEvent,
    RaffleTicketsMintedEvent,
    RaffleDrawStartedEvent,
    RaffleDrawWinnerRevealedEvent,
    RaffleTicketClaimedEvent,
    RaffleDrawResolvedEvent,
    RaffleDrawVoidedEvent,
    MatchSettingsUpdatedEvent,
    TeamCreatedEvent,
    PlayerJoinedTeamEvent,
    PlayerLeftTeamEvent,
    TeamRenamedEvent);
