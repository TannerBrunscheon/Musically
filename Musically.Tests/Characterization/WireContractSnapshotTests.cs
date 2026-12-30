using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Hubs;

namespace Musically.Tests.Characterization;

public sealed class WireContractSnapshotTests
{
    private static readonly JsonSerializerOptions WireJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    [Fact]
    public void GameHub_PublicRpcSurface_MatchesFrozenSnapshot()
    {
        string[] actualMethods = typeof(GameHub)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.Name != nameof(GameHub.OnDisconnectedAsync))
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .Select(FormatHubMethod)
            .ToArray();

        string[] expectedMethods =
        [
            "AddGameRound(String roomCode, String hostToken, String providerType, String? externalPlaylistId, String? playlistName, Int32 songCount) -> Task<RoomQueueDto> [Authorize=True]",
            "AddTrackToRoundQueue(String roomCode, String hostToken, Int32 gameRoundNumber, Guid trackId) -> Task<RoomQueueDto> [Authorize=True]",
            "AdjustPlayerScore(String roomCode, String hostToken, Guid playerId, Int32 gameRoundNumber, Int32 deltaPoints, String? reason) -> Task<ModerationPlayerDto> [Authorize=True]",
            "ClaimRaffleTicket(String roomCode, String playerSessionId, Int32 ticketNumber) -> Task<RaffleDrawPublicDto> [Authorize=False]",
            "CloseOpenHostRoom(String roomCode) -> Task [Authorize=True]",
            "CompleteScoreboardReveal(String roomCode, String hostToken) -> Task [Authorize=True]",
            "ConfirmPlaybackStarted(String roomCode, String hostToken, Guid roundId) -> Task [Authorize=True]",
            "CreateGameRoom(String hostName, Int32 totalRounds, Int32 songsPerRound, String providerType, String? externalPlaylistId, IReadOnlyList<RoundConfigInputDto>? roundConfigs, ScoringMode scoringMode, RoomOptionsDto? roomOptions, MatchEventSettingsDto? matchSettings) -> Task<CreateRoomResultDto> [Authorize=True]",
            "CreateTeam(String roomCode, String playerSessionId, String teamName) -> Task<RoomTeamDto> [Authorize=False]",
            "DrawRaffleTicket(String roomCode, String hostToken) -> Task<RaffleDrawPublicDto> [Authorize=True]",
            "FinishGame(String roomCode, String hostToken) -> Task [Authorize=True]",
            "GetActiveHostRoom() -> Task<ActiveHostRoomDto> [Authorize=True]",
            "GetDisplayPlayersPage(String roomCode, String displayToken, Int32 page, Int32 pageSize) -> Task<RoomPlayersPageDto> [Authorize=False]",
            "GetDisplayToken(String roomCode, String hostToken) -> Task<DisplayTokenResultDto> [Authorize=True]",
            "GetHostRaffleState(String roomCode, String hostToken) -> Task<RaffleHostLedgerDto> [Authorize=True]",
            "GetHostRoomChatHistory(String roomCode, String hostToken) -> Task<RoomChatHistoryDto> [Authorize=True]",
            "GetHostThemeGuesses(String roomCode, String hostToken, Int32 gameRoundNumber) -> Task<IReadOnlyList<ThemeGuessDto>> [Authorize=True]",
            "GetModerationRoster(String roomCode, String hostToken, String? search, Int32 page, Int32 pageSize) -> Task<ModerationRosterPageDto> [Authorize=True]",
            "GetRoomChatHistory(String roomCode, String playerSessionId) -> Task<RoomChatHistoryDto> [Authorize=False]",
            "GetRoomPlayersPage(String roomCode, Int32 page, Int32 pageSize) -> Task<RoomPlayersPageDto> [Authorize=True]",
            "GetRoomScoreboards(String roomCode) -> Task<RoomScoreboardsDto> [Authorize=False]",
            "GetUpcomingQueue(String roomCode, String hostToken) -> Task<RoomQueueDto> [Authorize=True]",
            "JoinRoomAsDisplay(String roomCode, String displayToken) -> Task [Authorize=False]",
            "JoinRoomAsHost(String roomCode, String hostToken) -> Task [Authorize=True]",
            "JoinRoomAsPlayer(String roomCode, String playerSessionId, String displayName) -> Task [Authorize=False]",
            "JoinTeam(String roomCode, String playerSessionId, String teamCode) -> Task<RoomTeamDto> [Authorize=False]",
            "KickPlayer(String roomCode, String hostToken, Guid playerId, String? reason) -> Task [Authorize=True]",
            "LeaveTeam(String roomCode, String playerSessionId) -> Task [Authorize=False]",
            "MarkRaffleTokenHandedOut(String roomCode, String hostToken) -> Task<RaffleDrawPublicDto> [Authorize=True]",
            "PassCurrentSong(String roomCode, String playerSessionId, Guid roundId) -> Task<Boolean> [Authorize=False]",
            "PausePlayback(String roomCode, String hostToken, Guid roundId) -> Task [Authorize=True]",
            "RecoverHostToken(String roomCode) -> Task<CreateRoomResultDto> [Authorize=True]",
            "RegenerateDisplayToken(String roomCode, String hostToken) -> Task<DisplayTokenResultDto> [Authorize=True]",
            "RemoveGameRound(String roomCode, String hostToken, Int32 gameRoundNumber) -> Task<RoomQueueDto> [Authorize=True]",
            "RemoveQueuedTrack(String roomCode, String hostToken, Int32 gameRoundNumber, Int32 songNumber) -> Task<RoomQueueDto> [Authorize=True]",
            "RenameTeam(String roomCode, String playerSessionId, String newTeamName) -> Task<RoomTeamDto> [Authorize=False]",
            "ReorderRoundQueue(String roomCode, String hostToken, Int32 gameRoundNumber, IReadOnlyList<Guid> orderedUpcomingTrackIds) -> Task<RoomQueueDto> [Authorize=True]",
            "ReplaceAndCreateGameRoom(String hostName, Int32 totalRounds, Int32 songsPerRound, String providerType, String? externalPlaylistId, IReadOnlyList<RoundConfigInputDto>? roundConfigs, ScoringMode scoringMode, RoomOptionsDto? roomOptions, MatchEventSettingsDto? matchSettings) -> Task<CreateRoomResultDto> [Authorize=True]",
            "ReplaceQueuedTrack(String roomCode, String hostToken, Int32 gameRoundNumber, Int32 songNumber, Guid replacementTrackId) -> Task<RoomQueueDto> [Authorize=True]",
            "ResolveDirectMessage(String roomCode, String hostToken, Guid messageId, Boolean isResolved) -> Task<RoomChatMessageDto> [Authorize=True]",
            "ResumePlayback(String roomCode, String hostToken, Guid roundId, Int32 audioCurrentTimeMs) -> Task [Authorize=True]",
            "SearchRoundPlaylistTracks(String roomCode, String hostToken, Int32 gameRoundNumber, String? query, Int32 limit) -> Task<IReadOnlyList<PlaylistTrackOptionDto>> [Authorize=True]",
            "SelectThemeWinner(String roomCode, String hostToken, Guid guessId) -> Task<ThemeGuessDto> [Authorize=True]",
            "SendHostChatMessage(String roomCode, String hostToken, String messageText, Nullable<Guid>? recipientPlayerId, Nullable<Guid>? replyToMessageId) -> Task<ChatSendOutcomeDto> [Authorize=True]",
            "SendRoomChatMessage(String roomCode, String playerSessionId, String messageText, ChatChannel channel) -> Task<ChatSendOutcomeDto> [Authorize=False]",
            "SetPlayerChatMute(String roomCode, String hostToken, Guid playerId, Boolean isMuted) -> Task<RoomChatMuteUpdatedDto> [Authorize=True]",
            "SetRoundSongCount(String roomCode, String hostToken, Int32 gameRoundNumber, Int32 targetSongCount) -> Task<RoomQueueDto> [Authorize=True]",
            "SetStageJoinQrOverlay(String roomCode, String hostToken, Boolean showJoinQrOverlay) -> Task [Authorize=True]",
            "ShuffleRoundQueue(String roomCode, String hostToken, Int32 gameRoundNumber) -> Task<RoomQueueDto> [Authorize=True]",
            "SkipCurrentSong(String roomCode, String hostToken, Guid roundId) -> Task [Authorize=True]",
            "StartNextRound(String roomCode, String hostToken) -> Task [Authorize=True]",
            "SubmitGuess(String roomCode, String playerSessionId, Guid roundId, String guessText) -> Task [Authorize=False]",
            "SubmitThemeGuess(String roomCode, String playerSessionId, String guessText) -> Task<ThemeGuessDto> [Authorize=False]",
            "SyncPlaybackTime(String roomCode, String hostToken, Guid roundId, Int32 audioCurrentTimeMs) -> Task [Authorize=True]",
            "UnselectThemeWinner(String roomCode, String hostToken, Guid guessId) -> Task<ThemeGuessDto> [Authorize=True]",
            "UpdateMatchSettings(String roomCode, String hostToken, MatchEventSettingsDto matchSettings) -> Task<MatchEventSettingsDto> [Authorize=True]",
            "UpdateRoomOptions(String roomCode, String hostToken, UpdateRoomOptionsInputDto options) -> Task<RoomOptionsDto> [Authorize=True]",
            "UpdateRoundPlaylist(String roomCode, String hostToken, Int32 gameRoundNumber, String providerType, String? externalPlaylistId, String? playlistName) -> Task<RoomQueueDto> [Authorize=True]",
            "UpdateRoundSongDuration(String roomCode, String hostToken, Int32 gameRoundNumber, Nullable<Int32>? songDurationSecondsOverride) -> Task<Nullable<Int32>> [Authorize=True]",
            "UpdateRoundThemeConfig(String roomCode, String hostToken, Int32 gameRoundNumber, RoundThemeConfigDto config) -> Task<RoundThemeConfigDto> [Authorize=True]",
            "VoidRaffleDraw(String roomCode, String hostToken) -> Task<RaffleDrawPublicDto> [Authorize=True]"
        ];

        Assert.Equal(expectedMethods, actualMethods);
    }

    [Fact]
    public void IGameClient_CallbackContract_MatchesFrozenSnapshot()
    {
        string[] actualCallbacks = typeof(IGameClient)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .Select(FormatCallbackMethod)
            .ToArray();

        string[] expectedCallbacks =
        [
            "ChatMessageRejected(ChatMessageRejectedDto rejection) -> Task",
            "DirectChatMessageReceived(RoomChatMessageDto message) -> Task",
            "DirectChatMessageResolved(Guid messageId, Boolean isResolved) -> Task",
            "DisplayConnectionCountUpdated(Int32 displayConnectionCount) -> Task",
            "DisplayTokenRevoked(String roomCode) -> Task",
            "FullStateSync(RoomSyncSnapshotDto snapshot) -> Task",
            "GameEnded(Int32 totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard) -> Task",
            "GuessAccepted(Guid roundId, String target, Int32 pointsAwarded, Int32 totalScore, Int32 rankInRound, Boolean fullySolved) -> Task",
            "GuessRejected(Guid roundId, String reason, Int32 cooldownMs) -> Task",
            "HostSongMetadataUpdated(HostActiveSongDto song) -> Task",
            "HostThemeGuessesUpdated(Int32 gameRoundNumber, IReadOnlyList<ThemeGuessDto> guesses) -> Task",
            "HostUpNextUpdated(HostUpNextSongDto? song) -> Task",
            "KickedFromRoom(String roomCode, String reason) -> Task",
            "LoadTrack(Guid roundId, String providerType, String playbackUri, Int32 startOffsetMs, Int32 durationMs) -> Task",
            "MatchSettingsUpdated(MatchEventSettingsDto settings) -> Task",
            "PlayerSolvedNotification(Guid playerId, String displayName, String target, Int32 pointsAwarded, Int32 totalScore, Int32 solveTimeMs, Boolean fullySolved) -> Task",
            "RaffleDrawUpdated(RaffleDrawPublicDto? draw) -> Task",
            "RaffleHostLedgerUpdated(RaffleHostLedgerDto ledger) -> Task",
            "RaffleTicketsAwarded(RaffleTicketAwardNotificationDto award) -> Task",
            "RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals) -> Task",
            "RoomChatMessageReceived(RoomChatMessageDto message) -> Task",
            "RoomChatMuteUpdated(RoomChatMuteUpdatedDto mute) -> Task",
            "RoomOptionsUpdated(RoomOptionsDto options) -> Task",
            "RoomQueueUpdated(RoomQueueDto queue) -> Task",
            "RoomRosterUpdated(Int32 activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers) -> Task",
            "RoomTeamsUpdated(IReadOnlyList<RoomTeamDto> teams) -> Task",
            "RoundPaused(Guid roundId, Int32 elapsedMs) -> Task",
            "RoundResumed(Guid roundId, Int32 elapsedMs) -> Task",
            "RoundStarted(Guid roundId, Int32 roundNumber, Int32 totalRounds, String initialTitleMask, String initialArtistMask, Int32 durationMs) -> Task",
            "RoundThemeUpdated(RoundThemeStateDto? theme) -> Task",
            "ScoreboardRevealCompleted() -> Task",
            "ScoreboardStepUpdated(Int32 revealedStepIndex, Int32 totalRevealSteps) -> Task",
            "SongContextUpdated(SongContextDto context) -> Task",
            "StageJoinQrOverlayUpdated(Boolean showJoinQrOverlay) -> Task",
            "StageSummaryUpdated(SummaryDetailsDto summary) -> Task",
            "StandingsUpdated(SummaryDetailsDto? summary, IReadOnlyList<PlayerSummaryDto> topPlayers) -> Task"
        ];

        Assert.Equal(expectedCallbacks, actualCallbacks);
    }

    [Fact]
    public void ContractsNamespace_PublicTypesAndWireJsonShapes_MatchFrozenSnapshots()
    {
        string[] actualPublicTypes = typeof(IGameClient).Assembly
            .GetTypes()
            .Where(t => t.IsPublic && t.Namespace == "Musically.API.Contracts")
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        string[] expectedPublicTypes =
        [
            nameof(AcceptLeagueHostInviteRequest),
            nameof(ActiveHostRoomDto),
            nameof(AddLeagueTeamMemberRequest),
            nameof(CharRevealDto),
            nameof(ChatChannel),
            nameof(ChatMessageRejectedDto),
            nameof(ChatOptionsDto),
            nameof(ChatSendOutcomeDto),
            nameof(CompetitionFormat),
            nameof(ConnectLeagueHostRequest),
            nameof(CreateLeagueHostInviteRequest),
            nameof(CreateLeagueRequest),
            nameof(CreateLeagueTeamRequest),
            nameof(CreateRoomResultDto),
            nameof(CreateSeasonRequest),
            nameof(CreatedLeagueHostInviteDto),
            nameof(DecayCurve),
            nameof(DisplayTokenResultDto),
            nameof(EndSongEarlyMode),
            nameof(GameRulesPreset),
            nameof(HostActiveSongDto),
            nameof(HostUpNextSongDto),
            nameof(IGameClient),
            nameof(JoinLeagueTeamRequest),
            nameof(LeagueDetailDto),
            nameof(LeagueEntityType),
            nameof(LeagueHostInviteDto),
            nameof(LeagueHostLookupDto),
            nameof(LeagueLeaveTeamResultDto),
            nameof(LeagueMemberDto),
            nameof(LeagueMemberRole),
            nameof(LeagueRecentMatchDto),
            nameof(LeagueSettingsDto),
            nameof(LeagueStandingsEntryDto),
            nameof(LeagueStandingsMemberDto),
            nameof(LeagueStandingsResponseDto),
            nameof(LeagueSummaryDto),
            nameof(LeagueTeamDto),
            nameof(LeagueTeamMemberDto),
            nameof(LeagueTeamRole),
            nameof(LeaveLeagueTeamRequest),
            nameof(MatchEventSettingsDto),
            nameof(MatchingRulesDto),
            nameof(ModerationPlayerDto),
            nameof(ModerationRosterPageDto),
            nameof(PacingRulesDto),
            nameof(PlayerSummaryDto),
            nameof(PlaylistTrackOptionDto),
            nameof(ProfileSeasonTrophyDto),
            nameof(QueuedSongSlotDto),
            nameof(RaffleDrawPublicDto),
            nameof(RaffleDrawStatus),
            nameof(RaffleHostLedgerDto),
            nameof(RaffleOptionsDto),
            nameof(RaffleRuleConfigDto),
            nameof(RaffleTicketAwardNotificationDto),
            nameof(RaffleTicketDto),
            nameof(RaffleTicketStatus),
            nameof(RegisterSeasonRosterRequest),
            nameof(RequiredTargets),
            nameof(RevealOrder),
            nameof(RevealRulesDto),
            nameof(RevealTarget),
            nameof(RevealTargetMode),
            nameof(RevealTargetWire),
            nameof(RoomChatHistoryDto),
            nameof(RoomChatMessageDto),
            nameof(RoomChatMuteUpdatedDto),
            nameof(RoomOptionsDto),
            nameof(RoomPlayersPageDto),
            nameof(RoomQueueDto),
            nameof(RoomRoundPlanDto),
            nameof(RoomScoreboardsDto),
            nameof(RoomStatus),
            nameof(RoomSyncSnapshotDto),
            nameof(RoomTeamDto),
            nameof(RosterTransferPolicy),
            nameof(RoundConfigInputDto),
            nameof(RoundQueueGroupDto),
            nameof(RoundThemeConfigDto),
            nameof(RoundThemeStateDto),
            nameof(ScoringMode),
            nameof(ScoringRulesDto),
            nameof(SeasonChampionDto),
            nameof(SeasonDetailDto),
            nameof(SeasonRosterCarryOver),
            nameof(SeasonRosterEntryDto),
            nameof(SeasonRosterMemberDto),
            nameof(SeasonRosterStatus),
            nameof(SeasonRulesDto),
            nameof(SeasonScoringMode),
            nameof(SeasonStandingsEntryDto),
            nameof(SeasonStandingsResponseDto),
            nameof(SeasonStatus),
            nameof(SeasonSummaryDto),
            nameof(SeasonTiebreaker),
            nameof(ShowWordStructure),
            nameof(SongContextDto),
            nameof(SummaryDetailsDto),
            nameof(SummaryKind),
            nameof(TeamRosterPolicy),
            nameof(ThemeGuessDto),
            nameof(ThemeRevealTiming),
            nameof(ThemeRewardType),
            nameof(ThemeRulesDto),
            nameof(TransferLeagueTeamCaptainRequest),
            nameof(TypoTolerance),
            nameof(UpdateLeagueDefaultRulesRequest),
            nameof(UpdateLeagueDefaultSeasonRulesRequest),
            nameof(UpdateLeagueSettingsRequest),
            nameof(UpdateRoomOptionsInputDto),
            nameof(UpdateSeasonRulesRequest),
            nameof(VoidLeagueMatchRequest)
        ];

        Assert.Equal(expectedPublicTypes, actualPublicTypes);

        Guid id1 = Guid.Parse("11111111-1111-4111-8111-111111111111");
        Guid id2 = Guid.Parse("22222222-2222-4222-8222-222222222222");

        PlayerSummaryDto playerSummary = new(id1, "Alice", 500, 250, true);
        RoomOptionsDto roomOptions = new(
            new ScoringRulesDto(ScoringMode: ScoringMode.Relative),
            new RevealRulesDto(),
            new MatchingRulesDto(),
            new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.Off),
            AutoAdvanceEnabled: true,
            SummaryDurationMs: 7000,
            ScoreboardRevealIntervalMs: 1000);
        RoomRoundPlanDto roundPlan = new(1, "local", null, "Demo", 2, 2, false, 1, false);
        HostActiveSongDto hostSong = new(id1, "Clean", "Raw", "Artist", null, "local", 1, 1, 2);
        SummaryDetailsDto summary = new(
            id1,
            SummaryKind.Song,
            RoomStatus.SongSummary,
            1,
            2,
            1,
            2,
            "Demo",
            ScoringMode.Relative,
            "Clean",
            "Artist",
            null,
            "Song Leaderboard",
            "Round Standings",
            1,
            [playerSummary],
            [playerSummary]);
        QueuedSongSlotDto slot = new(1, id2, "Clean", "Artist", null, "Queued");
        RoundQueueGroupDto group = new(1, "local", null, "Demo", 1, 1, false, false, false, [slot], 4);
        ModerationPlayerDto modPlayer = new(
            id1,
            "Alice",
            true,
            true,
            100,
            250,
            500,
            true,
            false,
            new Dictionary<int, int> { [1] = 250 });

        Assert.Equal(
            """{"roomCode":"ABCD","status":0,"hasLiveConnection":true}""",
            Serialize(new ActiveHostRoomDto("ABCD", RoomStatus.Lobby, true)));
        Assert.Equal(
            """{"index":3,"char":"A","target":1}""",
            Serialize(new CharRevealDto(3, 'A', RevealTarget.Artist)));
        Assert.Equal(
            """{"roomCode":"ABCD","hostToken":"ht","displayToken":"dt"}""",
            Serialize(new CreateRoomResultDto("ABCD", "ht", "dt")));
        Assert.Equal(
            """{"roomCode":"ABCD","displayToken":"dt"}""",
            Serialize(new DisplayTokenResultDto("ABCD", "dt")));
        const string expectedRoomOptionsJson =
            """{"scoring":{"scoringMode":1,"maxSongPoints":1000,"minFloorPoints":150,"titlePointSharePercent":50,"decayCurve":0,"wrongGuessPenalty":0,"relativeRoundTargetPoints":1000},"reveals":{"maxRevealPercent":100,"initialSilenceSeconds":8,"finalRevealBufferSeconds":4,"revealOrder":0,"revealTargetMode":0,"showWordStructure":0},"matching":{"requiredTargets":0,"wrongGuessCooldownMs":1000,"maxGuessesPerSong":null,"typoTolerance":1,"ignoreLeadingThe":true,"allowAmpersandSwap":true,"requireFeaturedArtist":false,"stripEditionTags":true},"pacing":{"allowPlayerPass":false,"endSongEarlyMode":0,"endSongEarlyThreshold":100,"lockRoomAfterStart":false,"hideLiveScoresUntilSummary":false,"showStageSolvers":true,"songDurationSeconds":60},"autoAdvanceEnabled":true,"summaryDurationMs":7000,"scoreboardRevealIntervalMs":1000,"raffles":null,"theme":null,"chat":null}""";
        Assert.Equal(expectedRoomOptionsJson, Serialize(roomOptions));
        Assert.Equal(
            """{"scoring":{"scoringMode":0,"maxSongPoints":1000,"minFloorPoints":150,"titlePointSharePercent":50,"decayCurve":0,"wrongGuessPenalty":0,"relativeRoundTargetPoints":1000},"reveals":null,"matching":null,"pacing":{"allowPlayerPass":false,"endSongEarlyMode":1,"endSongEarlyThreshold":100,"lockRoomAfterStart":false,"hideLiveScoresUntilSummary":false,"showStageSolvers":true,"songDurationSeconds":60},"autoAdvanceEnabled":false,"summaryDurationMs":4000,"scoreboardRevealIntervalMs":0,"raffles":null,"theme":null,"chat":null}""",
            Serialize(new UpdateRoomOptionsInputDto(
                Scoring: new ScoringRulesDto(ScoringMode: ScoringMode.Absolute),
                Pacing: new PacingRulesDto(EndSongEarlyMode: EndSongEarlyMode.AllSolved),
                AutoAdvanceEnabled: false,
                SummaryDurationMs: 4000,
                ScoreboardRevealIntervalMs: 0)));
        Assert.Equal(
            """{"roundId":"11111111-1111-4111-8111-111111111111","cleanTitle":"Clean","rawTitle":"Raw","artistName":"Artist","albumArtUrl":null,"providerType":"local","gameRoundNumber":1,"songNumber":1,"effectiveSongsInRound":2,"releaseYear":null}""",
            Serialize(hostSong));
        Assert.Equal(
            """{"roomCode":"ABCD","currentGameRoundNumber":1,"currentSongNumber":1,"rounds":[{"gameRoundNumber":1,"providerType":"local","externalPlaylistId":null,"playlistName":"Demo","configuredSongsCount":1,"effectiveSongsCount":1,"isCappedToPlaylist":false,"isStarted":false,"isCompleted":false,"songs":[{"songNumber":1,"trackId":"22222222-2222-4222-8222-222222222222","cleanTitle":"Clean","artistName":"Artist","albumArtUrl":null,"status":"Queued"}],"remainingPoolTracksCount":4,"isThemeRound":false,"secretThemeAnswer":null,"themeRevealTimingOverride":null,"themeRewardTypeOverride":null,"songDurationSecondsOverride":null}]}""",
            Serialize(new RoomQueueDto("ABCD", 1, 1, [group])));
        Assert.Equal(
            """{"trackId":"22222222-2222-4222-8222-222222222222","cleanTitle":"Clean","artistName":"Artist","albumArtUrl":null,"alreadyQueuedInRound":true}""",
            Serialize(new PlaylistTrackOptionDto(id2, "Clean", "Artist", null, true)));
        Assert.Equal(
            """{"roomCode":"ABCD","currentGameRoundNumber":1,"scoringMode":1,"totalCount":1,"page":1,"pageSize":20,"totalPages":1,"players":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","isRegistered":true,"isConnected":true,"currentSongScore":100,"currentRoundScore":250,"totalScore":500,"hasSolvedTitle":true,"hasSolvedArtist":false,"roundScores":{"1":250}}]}""",
            Serialize(new ModerationRosterPageDto("ABCD", 1, ScoringMode.Relative, 1, 1, 20, 1, [modPlayer])));
        Assert.Equal(
            """{"roundNumber":1,"providerType":"local","externalPlaylistId":"pl","playlistName":"Demo","songsPerRound":5,"isThemeRound":false,"secretThemeAnswer":null,"themeRevealTimingOverride":null,"themeRewardTypeOverride":null,"songDurationSecondsOverride":null}""",
            Serialize(new RoundConfigInputDto(1, "local", "pl", "Demo", 5)));
        Assert.Equal(
            """{"roundId":"11111111-1111-4111-8111-111111111111","gameRoundNumber":1,"totalGameRounds":2,"songNumber":1,"effectiveSongsInRound":2,"roundPlaylistName":"Demo","scoringMode":1}""",
            Serialize(new SongContextDto(id1, 1, 2, 1, 2, "Demo", ScoringMode.Relative)));
        Assert.Equal(
            """{"roomCode":"ABCD","summaryKind":0,"gameRoundNumber":1,"totalGameRounds":2,"songNumber":1,"effectiveSongsInRound":2,"scoringMode":1,"primaryTitle":"Song","secondaryTitle":"Round","primaryLeaderboard":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}],"secondaryLeaderboard":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}]}""",
            Serialize(new RoomScoreboardsDto("ABCD", SummaryKind.Song, 1, 2, 1, 2, ScoringMode.Relative, "Song", "Round", [playerSummary], [playerSummary])));
        Assert.Equal(
            """{"roomCode":"ABCD","totalCount":1,"page":1,"pageSize":10,"totalPages":1,"players":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}]}""",
            Serialize(new RoomPlayersPageDto("ABCD", 1, 1, 10, 1, [playerSummary])));
        Assert.Equal(
            $$"""{"roomCode":"ABCD","status":6,"roundNumber":1,"totalRounds":2,"currentRoundId":"11111111-1111-4111-8111-111111111111","currentTitleMask":"_","currentArtistMask":"_","elapsedMs":12000,"durationMs":60000,"hasSolvedTitle":true,"hasSolvedArtist":false,"callerTotalScore":500,"hostPlaybackProvider":"local","hostPlaybackUri":"/media/1","hostStartOffsetMs":0,"hostLastKnownAudioOffsetMs":12000,"topPlayers":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}],"gameRoundNumber":1,"songsPerRound":2,"songNumber":1,"effectiveSongsInRound":2,"roundPlaylistName":"Demo","scoringMode":1,"callerRoundScore":250,"callerSongScore":100,"roundPlans":[{"gameRoundNumber":1,"providerType":"local","externalPlaylistId":null,"playlistName":"Demo","configuredSongsCount":2,"effectiveSongsCount":2,"isCappedToPlaylist":false,"playedSongsCount":1,"isCompleted":false,"isThemeRound":false,"secretThemeAnswer":null,"themeRevealTimingOverride":null,"themeRewardTypeOverride":null,"songDurationSecondsOverride":null}],"summaryDetails":{"roundId":"11111111-1111-4111-8111-111111111111","summaryKind":0,"status":6,"gameRoundNumber":1,"totalGameRounds":2,"songNumber":1,"effectiveSongsInRound":2,"roundPlaylistName":"Demo","scoringMode":1,"songTitle":"Clean","songArtist":"Artist","albumArtUrl":null,"primaryTitle":"Song Leaderboard","secondaryTitle":"Round Standings","totalPlayerCount":1,"primaryTop":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}],"secondaryTop":[{"playerId":"11111111-1111-4111-8111-111111111111","displayName":"Alice","totalScore":500,"lastSongPoints":250,"isRegistered":true,"isTeam":false,"teamCode":null,"teamMembers":null}]},"hostActiveSong":{"roundId":"11111111-1111-4111-8111-111111111111","cleanTitle":"Clean","rawTitle":"Raw","artistName":"Artist","albumArtUrl":null,"providerType":"local","gameRoundNumber":1,"songNumber":1,"effectiveSongsInRound":2,"releaseYear":null},"scoreboardRevealCompleted":true,"roomOptions":{{expectedRoomOptionsJson}},"revealedStepIndex":0,"totalRevealSteps":0,"showJoinQrOverlay":false,"displayConnectionCount":0,"hostUpNextSong":null,"activeRaffleDraw":null,"callerRaffleTickets":null,"matchSettings":null,"teams":null,"callerTeamId":null,"roundTheme":null,"leagueId":null,"leagueName":null,"countsTowardStandings":true}""",
            Serialize(new RoomSyncSnapshotDto(
                "ABCD",
                RoomStatus.SongSummary,
                1,
                2,
                id1,
                "_",
                "_",
                12000,
                60000,
                true,
                false,
                500,
                "local",
                "/media/1",
                0,
                12000,
                [playerSummary],
                1,
                2,
                1,
                2,
                "Demo",
                ScoringMode.Relative,
                250,
                100,
                [roundPlan],
                summary,
                hostSong,
                true,
                roomOptions)));

        Assert.Equal("title", RevealTarget.Title.ToWire());
        Assert.Equal("artist", RevealTarget.Artist.ToWire());
        Assert.Equal(RevealTarget.Artist, RevealTargetWire.FromWire("ARTIST"));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Enum.GetValues<RoomStatus>().Select(v => (int)v).ToArray());
        Assert.Equal([0, 1], Enum.GetValues<ScoringMode>().Select(v => (int)v).ToArray());
        Assert.Equal([0, 1, 2], Enum.GetValues<SummaryKind>().Select(v => (int)v).ToArray());
        Assert.Equal([0, 1], Enum.GetValues<RevealTarget>().Select(v => (int)v).ToArray());
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, WireJsonOptions);

    private static string FormatHubMethod(MethodInfo method)
    {
        bool hasAuthorize = method.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).Length > 0;
        string parameters = string.Join(", ", method.GetParameters().Select(FormatParameter));
        return $"{method.Name}({parameters}) -> {FormatType(method.ReturnType)} [Authorize={hasAuthorize}]";
    }

    private static string FormatCallbackMethod(MethodInfo method)
    {
        string parameters = string.Join(", ", method.GetParameters().Select(FormatParameter));
        return $"{method.Name}({parameters}) -> {FormatType(method.ReturnType)}";
    }

    private static string FormatParameter(ParameterInfo p) =>
        $"{FormatType(p.ParameterType)}{(IsNullable(p) ? "?" : string.Empty)} {p.Name}";

    private static bool IsNullable(ParameterInfo p) =>
        new NullabilityInfoContext().Create(p).ReadState == NullabilityState.Nullable;

    private static string FormatType(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        string baseName = type.Name[..type.Name.IndexOf('`')];
        string args = string.Join(", ", type.GetGenericArguments().Select(FormatType));
        return $"{baseName}<{args}>";
    }
}
