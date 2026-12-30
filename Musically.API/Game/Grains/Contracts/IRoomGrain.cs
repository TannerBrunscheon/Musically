using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain RPC contract for a single trivia room keyed by uppercase <c>roomCode</c>.
/// Edge <c>Gateways/</c> invoke this contract while <see cref="RoomGrain"/> implements it.
/// </summary>
[EngineLayer(EngineTier.Host)]
public interface IRoomGrain : IGrainWithStringKey
{
    Task InitializeCreatedRoomAsync(InitializeCreatedRoomRequest request);

    Task<RoomSyncSnapshotDto> BindJoinedHostAsync(
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        bool isRecovery);

    Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId);

    Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinDirectoryResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId);

    Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize);

    Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId);

    Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task HandleDisconnectAsync(ConnectionRole role, string? playerSessionId, string connectionId);

    Task<StartRoundPreparation> PrepareStartNextRoundAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task CancelStartingRoundAsync(long startGeneration);

    Task CommitStartedRoundAsync(
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep);

    Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken);

    Task SetStageJoinQrOverlayAsync(Guid hostUserId, string hostToken, bool showJoinQrOverlay);

    Task<RoomScoreboardsDto> GetRoomScoreboardsAsync();

    Task ResetAutoAdvanceAfterFailureAsync();

    Task ConfirmPlaybackStartedAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task SubmitGuessAsync(string normalizedPlayerSessionId, Guid roundId, string guessText, string connectionId);

    Task<bool> PassCurrentSongAsync(string normalizedPlayerSessionId, Guid roundId);

    Task<GrainTickStepResult> RunTickStepAsync();

    // Stage display RPCs
    Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(Guid hostUserId, string hostToken, bool forceRotate);

    Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string displayToken,
        string connectionId);

    Task<DisplayPlayersPageOutcome> TryGetStageDisplayPlayersPageAsync(string displayToken, int page, int pageSize);

    // Room options RPCs
    Task<RoomOptionsDto> UpdateRoomOptionsAsync(Guid hostUserId, string hostToken, UpdateRoomOptionsInputDto options);

    // Drink raffle RPCs (#55)
    Task<RaffleHostLedgerDto> GetHostRaffleStateAsync(Guid hostUserId, string hostToken);
    Task<RaffleDrawPublicDto> DrawRaffleTicketAsync(Guid hostUserId, string hostToken);
    Task<RaffleDrawPublicDto> ClaimRaffleTicketAsync(string normalizedPlayerSessionId, int ticketNumber);
    Task<RaffleDrawPublicDto> MarkRaffleTokenHandedOutAsync(Guid hostUserId, string hostToken);
    Task<RaffleDrawPublicDto> VoidRaffleDrawAsync(Guid hostUserId, string hostToken);

    // Teams & Match / Event Settings RPCs
    Task<MatchEventSettingsDto> UpdateMatchSettingsAsync(
        Guid hostUserId,
        string hostToken,
        MatchEventSettingsDto matchSettings);

    Task<RoomTeamDto> CreateTeamAsync(string normalizedPlayerSessionId, string teamName);
    Task<RoomTeamDto> JoinTeamAsync(string normalizedPlayerSessionId, string teamCode);
    Task<RoomTeamDto> RenameTeamAsync(string normalizedPlayerSessionId, string newTeamName);
    Task LeaveTeamAsync(string normalizedPlayerSessionId);

    // Theme Round & Playlist Privacy RPCs (#69)
    Task<RoundThemeConfigDto> UpdateRoundThemeConfigAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        RoundThemeConfigDto config);

    Task<int?> UpdateRoundSongDurationAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int? songDurationSecondsOverride);

    Task<ThemeGuessDto> SubmitThemeGuessAsync(string normalizedPlayerSessionId, string guessText);
    Task<IReadOnlyList<ThemeGuessDto>> GetHostThemeGuessesAsync(Guid hostUserId, string hostToken, int gameRoundNumber);
    Task<ThemeGuessDto> SelectThemeWinnerAsync(Guid hostUserId, string hostToken, Guid guessId);
    Task<ThemeGuessDto> UnselectThemeWinnerAsync(Guid hostUserId, string hostToken, Guid guessId);

    // Room Chat & Direct-to-Host Messaging RPCs (#68)
    Task<ChatSendOutcomeDto> SendRoomChatMessageAsync(
        string normalizedPlayerSessionId,
        string messageText,
        ChatChannel channel,
        string connectionId);

    Task<ChatSendOutcomeDto> SendHostChatMessageAsync(
        Guid hostUserId,
        string hostToken,
        string messageText,
        Guid? recipientPlayerId,
        Guid? replyToMessageId);

    Task<RoomChatMessageDto?> ResolveDirectMessageAsync(
        Guid hostUserId,
        string hostToken,
        Guid messageId,
        bool isResolved);

    Task<RoomChatHistoryDto> GetRoomChatHistoryForHostAsync(Guid hostUserId, string hostToken);

    Task<RoomChatHistoryDto> GetRoomChatHistoryForPlayerAsync(string normalizedPlayerSessionId);

    Task<RoomChatMuteUpdatedDto> SetPlayerChatMuteAsync(
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        bool isMuted);

    // Moderation RPCs
    Task<ModerationRosterPageDto> GetModerationRosterAsync(
        Guid hostUserId,
        string hostToken,
        string? search,
        int page,
        int pageSize);

    Task<ModerationPlayerDto> AdjustPlayerScoreAsync(
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? reason);

    Task KickPlayerAsync(Guid hostUserId, string hostToken, Guid playerId, string? reason);

    // Round queue RPCs
    Task<Guid[]> GetMissingQueueTrackIdsAsync(
        Guid hostUserId,
        string hostToken,
        int? gameRoundNumber,
        bool includePool,
        Guid? validatePoolTrackId = null);

    Task<RoomQueueDto> GetUpcomingQueueAsync(
        Guid hostUserId,
        string hostToken,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<IReadOnlyList<PlaylistTrackOptionDto>> SearchRoundPlaylistTracksAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        string? query,
        int limit,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<RoomQueueDto> ReorderRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<Guid> orderedUpcomingTrackIds);

    Task<RoomQueueDto> ReplaceQueuedTrackAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber,
        Guid replacementTrackId,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<RoomQueueDto> AddTrackToRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        Guid trackId,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<RoomQueueDto> RemoveQueuedTrackAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int songNumber);

    Task<RoomQueueDto> SetRoundSongCountAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        int targetSongCount,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<RoomQueueDto> ShuffleRoundQueueAsync(
        Guid hostUserId,
        string hostToken,
        int gameRoundNumber,
        IReadOnlyList<SelectedTrack>? prefetchedTracks = null);

    Task<long> EnsureHostAndUnstartedRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber);

    Task<long> EnsureHostCanAddRoundAsync(Guid hostUserId, string hostToken);

    Task<RoomQueueDto> AddGameRoundAsync(AddGameRoundRequest request);

    Task<RoomQueueDto> RemoveGameRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber);

    Task<RoomQueueDto> CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest request);

    // Recovery, Heartbeat & Replay RPCs
    Task WakeRecoveredRoomAsync();

    Task PublishHeartbeatIfActiveAsync();

    Task<HostRoomActivityOutcome?> GetHostRoomActivityAsync();

    Task<bool> RunInactivityCheckAsync();

    Task<GrainLiveReplayOutcome> GetLiveReplaySnapshotAsync();
}

/// <summary>
/// [Layer 3] Grain request payload for dynamically appending an unstarted future game round mid-game.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record AddGameRoundRequest(
    [property: Id(0)] Guid HostUserId,
    [property: Id(1)] string HostToken,
    [property: Id(2)] string ProviderType,
    [property: Id(3)] string? ExternalPlaylistId,
    [property: Id(4)] string? PlaylistName,
    [property: Id(5)] int SongCount,
    [property: Id(6)] IReadOnlyList<SelectedTrack> ResolvedTracks,
    [property: Id(7)] Guid[] DistinctIds,
    [property: Id(8)] long ExpectedQueueRevision = 0);
