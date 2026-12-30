using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Pure deterministic state-transition reducer applying an ordered <see cref="RoomEventEnvelope"/>
/// onto <see cref="RoomRuntimeState"/> without wall-clock calls or I/O.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure deterministic RoomEvent state reducer")]
public static class RoomEventReducer
{
    public static void Apply(RoomRuntimeState state, RoomEventEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(envelope);

        switch (envelope.Payload)
        {
            case RoomCreatedEvent created:
                RoomLifecycleEventApplier.ApplyRoomCreated(state, created);
                break;
            case HostJoinedEvent hostJoined:
                RoomLifecycleEventApplier.ApplyHostJoined(state, envelope, hostJoined);
                break;
            case HostTokenRecoveredEvent recovered:
                RoomLifecycleEventApplier.ApplyHostTokenRecovered(state, envelope, recovered);
                break;
            case DisplayTokenRotatedEvent rotated:
                RoomLifecycleEventApplier.ApplyDisplayTokenRotated(state, rotated);
                break;
            case DisplayJoinedEvent displayJoined:
                RoomLifecycleEventApplier.ApplyDisplayJoined(state, envelope, displayJoined);
                break;
            case PlayerJoinedEvent playerJoined:
                RoomLifecycleEventApplier.ApplyPlayerJoined(state, envelope, playerJoined);
                break;
            case PlayerClaimedEvent playerClaimed:
                RoomLifecycleEventApplier.ApplyPlayerClaimed(state, playerClaimed);
                break;
            case PlayerDisconnectedEvent playerDisconnected:
                RoomLifecycleEventApplier.ApplyPlayerDisconnected(state, envelope, playerDisconnected);
                break;
            case HostOrDisplayDisconnectedEvent hostOrDisplayDisconnected:
                RoomLifecycleEventApplier.ApplyHostOrDisplayDisconnected(state, envelope, hostOrDisplayDisconnected);
                break;
            case GameFinishedEvent gameFinished:
                RoomLifecycleEventApplier.ApplyGameFinished(state, gameFinished);
                break;
            case RoundStartedEvent roundStarted:
                RoomGameplayEventApplier.ApplyRoundStarted(state, envelope, roundStarted);
                break;
            case PlaybackStartedEvent playbackStarted:
                RoomGameplayEventApplier.ApplyPlaybackStarted(state, envelope, playbackStarted);
                break;
            case CharRevealedEvent charRevealed:
                RoomGameplayEventApplier.ApplyCharRevealed(state, charRevealed);
                break;
            case GuessRejectedEvent guessRejected:
                RoomGameplayEventApplier.ApplyGuessRejected(state, envelope, guessRejected);
                break;
            case PartSolvedEvent partSolved:
                RoomGameplayEventApplier.ApplyPartSolved(state, envelope, partSolved);
                break;
            case PlayerPassedEvent playerPassed:
                RoomGameplayEventApplier.ApplyPlayerPassed(state, envelope, playerPassed);
                break;
            case PlaybackPausedEvent playbackPaused:
                RoomGameplayEventApplier.ApplyPlaybackPaused(state, envelope, playbackPaused);
                break;
            case PlaybackResumedEvent playbackResumed:
                RoomGameplayEventApplier.ApplyPlaybackResumed(state, envelope, playbackResumed);
                break;
            case PlaybackDriftAdjustedEvent playbackDriftAdjusted:
                RoomGameplayEventApplier.ApplyPlaybackDriftAdjusted(state, envelope, playbackDriftAdjusted);
                break;
            case RoundCompletedEvent roundCompleted:
                RoomGameplayEventApplier.ApplyRoundCompleted(state, envelope, roundCompleted);
                break;
            case ScoreboardRevealStepAdvancedEvent stepAdvanced:
                RoomGameplayEventApplier.ApplyScoreboardRevealStepAdvanced(state, envelope, stepAdvanced);
                break;
            case ScoreboardRevealCompletedEvent:
                RoomGameplayEventApplier.ApplyScoreboardRevealCompleted(state, envelope);
                break;
            case SummaryAutoAdvanceStartedEvent:
                RoomGameplayEventApplier.ApplySummaryAutoAdvanceStarted(state);
                break;
            case SummaryAutoAdvanceResetEvent autoAdvanceReset:
                RoomGameplayEventApplier.ApplySummaryAutoAdvanceReset(state, envelope, autoAdvanceReset);
                break;
            case RoomOptionsUpdatedEvent optionsUpdated:
                RoomControlEventApplier.ApplyRoomOptionsUpdated(state, envelope, optionsUpdated);
                break;
            case ScoreAdjustedEvent scoreAdjusted:
                RoomControlEventApplier.ApplyScoreAdjusted(state, scoreAdjusted);
                break;
            case PlayerKickedEvent playerKicked:
                RoomControlEventApplier.ApplyPlayerKicked(state, playerKicked);
                break;
            case RoundQueueUpdatedEvent queueUpdated:
                RoomControlEventApplier.ApplyRoundQueueUpdated(state, queueUpdated);
                break;
            case RoundPlaylistUpdatedEvent playlistUpdated:
                RoomControlEventApplier.ApplyRoundPlaylistUpdated(state, playlistUpdated);
                break;
            case QueueShrunkSummaryCompletedEvent shrinkCompleted:
                RoomControlEventApplier.ApplyQueueShrunkSummaryCompleted(state, envelope, shrinkCompleted);
                break;
            case RoundPlanAddedEvent planAdded:
                RoomControlEventApplier.ApplyRoundPlanAdded(state, planAdded);
                break;
            case RoundPlanRemovedEvent planRemoved:
                RoomControlEventApplier.ApplyRoundPlanRemoved(state, envelope, planRemoved);
                break;
            case StageJoinQrOverlaySetEvent qrOverlaySet:
                RoomControlEventApplier.ApplyStageJoinQrOverlaySet(state, qrOverlaySet);
                break;
            case RaffleTicketsMintedEvent raffleMinted:
                RoomRaffleEventApplier.ApplyTicketsMinted(state, raffleMinted);
                break;
            case RaffleDrawStartedEvent raffleStarted:
                RoomRaffleEventApplier.ApplyDrawStarted(state, envelope, raffleStarted);
                break;
            case RaffleDrawWinnerRevealedEvent raffleRevealed:
                RoomRaffleEventApplier.ApplyDrawWinnerRevealed(state, raffleRevealed);
                break;
            case RaffleTicketClaimedEvent raffleClaimed:
                RoomRaffleEventApplier.ApplyTicketClaimed(state, raffleClaimed);
                break;
            case RaffleDrawResolvedEvent raffleResolved:
                RoomRaffleEventApplier.ApplyDrawResolved(state, raffleResolved);
                break;
            case RaffleDrawVoidedEvent raffleVoided:
                RoomRaffleEventApplier.ApplyDrawVoided(state, raffleVoided);
                break;
            case MatchSettingsUpdatedEvent matchSettingsUpdated:
                RoomTeamEventApplier.ApplyMatchSettingsUpdated(state, matchSettingsUpdated);
                break;
            case TeamCreatedEvent teamCreated:
                RoomTeamEventApplier.ApplyTeamCreated(state, envelope, teamCreated);
                break;
            case PlayerJoinedTeamEvent playerJoinedTeam:
                RoomTeamEventApplier.ApplyPlayerJoinedTeam(state, playerJoinedTeam);
                break;
            case PlayerLeftTeamEvent playerLeftTeam:
                RoomTeamEventApplier.ApplyPlayerLeftTeam(state, playerLeftTeam);
                break;
            case TeamRenamedEvent teamRenamed:
                RoomTeamEventApplier.ApplyTeamRenamed(state, teamRenamed);
                break;
            case RoundThemeConfigUpdatedEvent themeConfigUpdated:
                RoomThemeEventApplier.ApplyConfigUpdated(state, themeConfigUpdated);
                break;
            case RoundSongDurationUpdatedEvent roundSongDurationUpdated:
                RoomThemeEventApplier.ApplySongDurationUpdated(state, roundSongDurationUpdated);
                break;
            case ThemeGuessSubmittedEvent themeGuessSubmitted:
                RoomThemeEventApplier.ApplyGuessSubmitted(state, envelope, themeGuessSubmitted);
                break;
            case ThemeWinnerSelectedEvent themeWinnerSelected:
                RoomThemeEventApplier.ApplyWinnerSelected(state, envelope, themeWinnerSelected);
                break;
            case ThemeWinnerUnselectedEvent themeWinnerUnselected:
                RoomThemeEventApplier.ApplyWinnerUnselected(state, themeWinnerUnselected);
                break;
            default:
                throw new InvalidOperationException($"Unsupported room event payload: {envelope.Payload.GetType().Name}.");
        }

        if (IsActivityEvent(envelope.Payload))
        {
            state.LastActivityUtc = envelope.OccurredAtUtc;
        }
    }

    private static bool IsActivityEvent(RoomEvent payload) =>
        payload.Value is RoomCreatedEvent
            or HostJoinedEvent
            or HostTokenRecoveredEvent
            or DisplayJoinedEvent
            or PlayerJoinedEvent
            or PlayerClaimedEvent
            or RoundStartedEvent
            or PlaybackStartedEvent
            or PlaybackResumedEvent
            or PlaybackDriftAdjustedEvent
            or PartSolvedEvent
            or PlayerPassedEvent
            or RoundCompletedEvent
            or ScoreboardRevealStepAdvancedEvent
            or ScoreboardRevealCompletedEvent
            or RoomOptionsUpdatedEvent
            or ScoreAdjustedEvent
            or PlayerKickedEvent
            or RoundQueueUpdatedEvent
            or RoundPlaylistUpdatedEvent
            or QueueShrunkSummaryCompletedEvent
            or RoundPlanAddedEvent
            or RoundPlanRemovedEvent
            or StageJoinQrOverlaySetEvent
            or RaffleTicketsMintedEvent
            or RaffleDrawStartedEvent
            or RaffleDrawWinnerRevealedEvent
            or RaffleTicketClaimedEvent
            or RaffleDrawResolvedEvent
            or RaffleDrawVoidedEvent
            or MatchSettingsUpdatedEvent
            or TeamCreatedEvent
            or PlayerJoinedTeamEvent
            or PlayerLeftTeamEvent
            or TeamRenamedEvent
            or RoundThemeConfigUpdatedEvent
            or RoundSongDurationUpdatedEvent
            or ThemeGuessSubmittedEvent
            or ThemeWinnerSelectedEvent
            or ThemeWinnerUnselectedEvent;
}
