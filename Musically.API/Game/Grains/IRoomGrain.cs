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
        RoomSyncSnapshotDto dbSnapshot,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        RoomMusicSourceMetadata musicSource,
        bool isRecovery);

    Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId);

    Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId);

    Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize);

    Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId);

    Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task HandleDisconnectAsync(ConnectionRole role, string? playerSessionId, string connectionId);

    Task<StartRoundPreparation> PrepareStartNextRoundAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task CancelStartingRoundAsync();

    Task CommitStartedRoundAsync(
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep);

    Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken);

    Task NotifyStageRevealCompletedAsync(string displayToken);

    Task<RoomScoreboardsDto> GetRoomScoreboardsAsync();

    Task ResetAutoAdvanceAfterFailureAsync();

    Task ConfirmPlaybackStartedAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task SubmitGuessAsync(string normalizedPlayerSessionId, Guid roundId, string guessText, string connectionId);

    Task<GrainTickStepResult> RunTickStepAsync();

    // Stage display RPCs
    Task<DisplayTokenResultDto> GetOrRotateDisplayTokenAsync(Guid hostUserId, string hostToken, bool forceRotate);

    Task<DisplayJoinCheckOutcome> CheckDisplayJoinAsync(string displayToken);

    Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
        string displayToken,
        string connectionId,
        RoomSyncSnapshotDto? dbSnapshot = null,
        RoomMusicSourceMetadata? musicSource = null);

    Task<DisplayPlayersPageOutcome> TryGetDisplayPlayersPageAsync(string displayToken, int page, int pageSize);

    // Room options RPCs
    Task<RoomOptionsDto> UpdateRoomOptionsAsync(Guid hostUserId, string hostToken, UpdateRoomOptionsInputDto options);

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

    Task EnsureHostAndUnstartedRoundAsync(Guid hostUserId, string hostToken, int gameRoundNumber);

    Task<RoomQueueDto> CommitUpdatedRoundPlaylistAsync(CommitUpdatedPlaylistRequest request);

    // Recovery, Heartbeat & Replay RPCs
    Task RecoverAbandonedRoomAsync(RecoveredRoomRecord recovered);

    Task PublishHeartbeatIfActiveAsync();

    Task<HostRoomActivityOutcome?> GetHostRoomActivityAsync();

    Task<bool> RunInactivityCheckAsync();

    Task<GrainLiveReplayOutcome> GetLiveReplaySnapshotAsync();
}
