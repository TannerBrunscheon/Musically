namespace Musically.API.Contracts;

/// <summary>
/// Strongly-typed SignalR client callback contract for GameHub.
/// </summary>
public interface IGameClient
{
    // Host-only commands
    Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs);
    Task PlayerSolvedNotification(
        Guid playerId,
        string displayName,
        string target,
        int pointsAwarded,
        int totalScore,
        int solveTimeMs,
        bool fullySolved);
    Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers);
    Task HostSongMetadataUpdated(HostActiveSongDto song) => Task.CompletedTask;
    Task HostUpNextUpdated(HostUpNextSongDto? song) => Task.CompletedTask;
    Task RaffleHostLedgerUpdated(RaffleHostLedgerDto ledger) => Task.CompletedTask;
    Task HostThemeGuessesUpdated(int gameRoundNumber, IReadOnlyList<ThemeGuessDto> guesses) => Task.CompletedTask;
    Task RoomQueueUpdated(RoomQueueDto queue) => Task.CompletedTask;
    Task DisplayConnectionCountUpdated(int displayConnectionCount) => Task.CompletedTask;

    // Shared Host + Stage + Player delta events
    Task RoundStarted(
        Guid roundId,
        int roundNumber,
        int totalRounds,
        string initialTitleMask,
        string initialArtistMask,
        int durationMs);
    Task SongContextUpdated(SongContextDto context) => Task.CompletedTask;
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundPaused(Guid roundId, int elapsedMs);
    Task RoundResumed(Guid roundId, int elapsedMs);
    Task StageSummaryUpdated(SummaryDetailsDto summary) => Task.CompletedTask;
    Task StandingsUpdated(SummaryDetailsDto? summary, IReadOnlyList<PlayerSummaryDto> topPlayers) => Task.CompletedTask;
    Task ScoreboardStepUpdated(int revealedStepIndex, int totalRevealSteps) => Task.CompletedTask;
    Task ScoreboardRevealCompleted() => Task.CompletedTask;
    Task StageJoinQrOverlayUpdated(bool showJoinQrOverlay) => Task.CompletedTask;
    Task RaffleDrawUpdated(RaffleDrawPublicDto? draw) => Task.CompletedTask;
    Task RoundThemeUpdated(RoundThemeStateDto? theme) => Task.CompletedTask;
    Task MatchSettingsUpdated(MatchEventSettingsDto settings) => Task.CompletedTask;
    Task RoomTeamsUpdated(IReadOnlyList<RoomTeamDto> teams) => Task.CompletedTask;
    Task RoomOptionsUpdated(RoomOptionsDto options) => Task.CompletedTask;
    Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard);

    // Caller-specific responses
    Task GuessAccepted(
        Guid roundId,
        string target,
        int pointsAwarded,
        int totalScore,
        int rankInRound,
        bool fullySolved);
    Task GuessRejected(Guid roundId, string reason, int cooldownMs);
    Task FullStateSync(RoomSyncSnapshotDto snapshot);
    Task RaffleTicketsAwarded(RaffleTicketAwardNotificationDto award) => Task.CompletedTask;
    Task KickedFromRoom(string roomCode, string reason) => Task.CompletedTask;
    Task DisplayTokenRevoked(string roomCode) => Task.CompletedTask;

    // Room chat & direct-to-host messaging (#68) — never emitted to :display
    Task RoomChatMessageReceived(RoomChatMessageDto message) => Task.CompletedTask;
    Task DirectChatMessageReceived(RoomChatMessageDto message) => Task.CompletedTask;
    Task DirectChatMessageResolved(Guid messageId, bool isResolved) => Task.CompletedTask;
    Task ChatMessageRejected(ChatMessageRejectedDto rejection) => Task.CompletedTask;
    Task RoomChatMuteUpdated(RoomChatMuteUpdatedDto mute) => Task.CompletedTask;
}
