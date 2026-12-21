using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Music;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Gateways;

/// <summary>
/// Edge coordinator for room creation (external track resolution + DB persistence)
/// and explicit game finish dispatch through <see cref="IRoomGrain"/>.
/// </summary>
public sealed class RoomLifecycleService(
    ActiveRoomRegistry activeRooms,
    IGrainFactory grains,
    IRoomCreationStore roomCreation,
    IRoomLifecycleStore roomLifecycle,
    ConnectionPresenceService presence,
    GameTimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null,
    ILeagueStore? leagueStore = null)
{
    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance = false,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        string providerType = "local",
        string? externalPlaylistId = null,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            connectionId,
            autoAdvance,
            summaryDurationMs,
            providerType,
            externalPlaylistId,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            cancellationToken: cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance,
        int summaryDurationMs,
        string providerType,
        string? externalPlaylistId,
        int songsPerRound,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode = ScoringMode.Absolute,
        CancellationToken cancellationToken = default,
        bool endSongEarlyEnabled = true,
        int scoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs,
        bool replaceExistingRoom = false,
        RoomOptionsDto? roomOptions = null,
        MatchEventSettingsDto? matchSettings = null,
        Guid? leagueId = null,
        bool countsTowardStandings = true)
    {
        IReadOnlyList<string> priorOpenCodes = await ProbePriorHostRoomsAsync(
            hostUserId,
            replaceExistingRoom,
            cancellationToken);

        int clampedRounds = RoomDomainRules.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = RoomDomainRules.ClampSongsPerRound(songsPerRound);
        RoomOptionsDto initialOptions = RoomOptionsNormalizer.NormalizeOptions(
            roomOptions ?? new RoomOptionsDto(
                Scoring: new ScoringRulesDto(ScoringMode: scoringMode),
                Reveals: new RevealRulesDto(),
                Matching: new MatchingRulesDto(),
                Pacing: new PacingRulesDto(
                    EndSongEarlyMode: endSongEarlyEnabled ? EndSongEarlyMode.AllSolved : EndSongEarlyMode.Off),
                AutoAdvanceEnabled: autoAdvance,
                SummaryDurationMs: summaryDurationMs,
                ScoreboardRevealIntervalMs: scoreboardRevealIntervalMs));
        int clampedSummaryDurationMs = initialOptions.SummaryDurationMs;
        int validatedRevealIntervalMs = initialOptions.ScoreboardRevealIntervalMs;
        ScoringMode effectiveScoringMode = initialOptions.Scoring.ScoringMode;
        bool effectiveAutoAdvance = initialOptions.AutoAdvanceEnabled;
        bool effectiveEndSongEarly = initialOptions.Pacing.EndSongEarlyMode != EndSongEarlyMode.Off;

        BuiltRoomPlanResult built = await RoomCreationPlanner.BuildAsync(
            providerRegistry,
            hostUserId,
            clampedRounds,
            clampedSongsPerRound,
            clampedSummaryDurationMs,
            validatedRevealIntervalMs,
            effectiveAutoAdvance,
            effectiveEndSongEarly,
            providerType,
            externalPlaylistId,
            roundConfigs,
            effectiveScoringMode,
            cancellationToken);

        await FinishPriorHostRoomsAsync(hostUserId, priorOpenCodes, cancellationToken);

        CreateRoomResultDto result = await roomCreation.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            activeRooms.OwnerInstanceId,
            built.NormalizedDefaultProvider,
            built.NormalizedDefaultPlaylistId,
            built.PrimaryPlaylistTrackIds,
            built.HierarchyOptions,
            cancellationToken);

        string sanitizedHostName = RoomInputGuards.NormalizeDisplayName(hostName, "Host");
        string hostTokenHash = SecurityGuards.HashHostToken(result.HostToken);
        string displayToken = string.IsNullOrWhiteSpace(result.DisplayToken)
            ? SecurityGuards.GenerateHostToken()
            : result.DisplayToken;
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);
        if (string.IsNullOrWhiteSpace(result.DisplayToken))
        {
            await roomLifecycle.UpdateDisplayTokenHashAsync(result.RoomCode, displayTokenHash, cancellationToken);
            result = result with { DisplayToken = displayToken };
        }

        await presence.UnbindIfChangedAsync(
            connectionId,
            result.RoomCode,
            ConnectionRole.Host,
            playerSessionId: null,
            cancellationToken);

        string? leagueName = null;
        if (leagueId.HasValue && leagueStore is not null)
        {
            LeagueMemberRole? role = await leagueStore.GetMemberRoleAsync(leagueId.Value, hostUserId, cancellationToken);
            if (role is null)
            {
                throw new InvalidOperationException("You must be an authorized League Host or Admin to create a League match.");
            }

            IReadOnlyList<LeagueSummaryDto> leagues = await leagueStore.ListForUserAsync(hostUserId, cancellationToken);
            leagueName = leagues.FirstOrDefault(l => l.LeagueId == leagueId.Value)?.Name;
        }

        InitializeCreatedRoomRequest grainRequest = new(
            result.RoomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            initialOptions,
            displayToken,
            displayTokenHash,
            built.NormalizedDefaultProvider,
            built.NormalizedDefaultPlaylistId,
            built.PrimaryPlaylistTrackIds,
            built.RoundPlanStates.Select(p => p.ToSpec()).ToArray(),
            built.AllResolvedSelectedTracks,
            timeProvider.GetUtcNow(),
            connectionId,
            matchSettings,
            leagueId,
            leagueName,
            countsTowardStandings);

        await grains.GetGrain<IRoomGrain>(result.RoomCode).InitializeCreatedRoomAsync(grainRequest);
        return result;
    }

    public async Task<ActiveHostRoomDto?> GetActiveHostRoomAsync(
        Guid hostUserId,
        CancellationToken cancellationToken = default)
    {
        if (hostUserId == Guid.Empty)
        {
            return null;
        }

        IReadOnlyList<ActiveHostRoomDto> protectedRooms =
            await CollectProtectedHostRoomsAsync(hostUserId, cancellationToken);
        return protectedRooms.Count > 0 ? protectedRooms[0] : null;
    }

    public async Task CloseOpenHostRoomAsync(
        Guid hostUserId,
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        IReadOnlyList<string> openCodes = await roomLifecycle.GetOpenRoomCodesByHostAsync(hostUserId, cancellationToken);
        if (!openCodes.Contains(normalizedCode, StringComparer.Ordinal))
        {
            if (await roomLifecycle.GetRoomStatusAsync(normalizedCode, cancellationToken) == RoomStatus.Finished)
            {
                return;
            }

            throw new InvalidOperationException($"Open room '{normalizedCode}' was not found.");
        }

        await FinishPriorHostRoomsAsync(hostUserId, [normalizedCode], cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ProbePriorHostRoomsAsync(
        Guid hostUserId,
        bool replaceExistingRoom,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ActiveHostRoomDto> protectedRooms =
            await CollectProtectedHostRoomsAsync(hostUserId, cancellationToken);

        if (!replaceExistingRoom && protectedRooms.Count > 0)
        {
            ActiveHostRoomDto conflict = protectedRooms[0];
            throw new InvalidOperationException(
                $"ACTIVE_HOST_ROOM:{conflict.RoomCode}:You already have an active room ({conflict.RoomCode}). Close it or return to it before creating a new one.");
        }

        return protectedRooms.Select(r => r.RoomCode).ToArray();
    }

    private async Task<IReadOnlyList<ActiveHostRoomDto>> CollectProtectedHostRoomsAsync(
        Guid hostUserId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> openCodes = await roomLifecycle.GetOpenRoomCodesByHostAsync(hostUserId, cancellationToken);
        if (openCodes.Count == 0)
        {
            return [];
        }

        List<string> expiredOrDehydratedCodes = [];
        List<ActiveHostRoomDto> protectedRooms = [];

        foreach (string priorCode in openCodes)
        {
            HostRoomActivityOutcome? activity = await grains.GetGrain<IRoomGrain>(priorCode).GetHostRoomActivityAsync();
            if (activity is { IsRecoverable: true })
            {
                protectedRooms.Add(new ActiveHostRoomDto(priorCode, activity.Status, activity.HasLiveConnection));
            }
            else
            {
                expiredOrDehydratedCodes.Add(priorCode);
            }
        }

        // Silently close expired (> 3h Lobby / > 1h Active disconnected) prior rooms first so stale rows never leak.
        if (expiredOrDehydratedCodes.Count > 0)
        {
            await FinishPriorHostRoomsAsync(hostUserId, expiredOrDehydratedCodes, cancellationToken);
        }

        return protectedRooms;
    }

    private async Task FinishPriorHostRoomsAsync(
        Guid hostUserId,
        IReadOnlyList<string> priorOpenCodes,
        CancellationToken cancellationToken)
    {
        foreach (string priorCode in priorOpenCodes)
        {
            try
            {
                await grains.GetGrain<IRoomGrain>(priorCode).FinishGameAsync(hostUserId, hostToken: null, allowAutoAdvance: true);
            }
            catch (InvalidOperationException)
            {
                if (await roomLifecycle.GetRoomStatusAsync(priorCode, cancellationToken) != RoomStatus.Finished)
                {
                    await roomLifecycle.FinishRoomAsync(priorCode, cancellationToken);
                }
            }
        }
    }
}
