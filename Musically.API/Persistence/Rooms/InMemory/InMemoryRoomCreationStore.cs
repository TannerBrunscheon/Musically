using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.InMemory;

public sealed class InMemoryRoomCreationStore(InMemoryRoomDatabase database) : IRoomCreationStore
{
    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<Guid>? playlistTrackIds = null,
        CreateRoomHierarchyOptions? hierarchyOptions = null,
        CancellationToken cancellationToken = default)
    {
        _ = hostName;
        cancellationToken.ThrowIfCancellationRequested();

        int clamped = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(hierarchyOptions?.SongsPerRound ?? 1);
        ScoringMode scoringMode = hierarchyOptions?.ScoringMode ?? ScoringMode.Absolute;
        bool endSongEarlyEnabled = hierarchyOptions?.EndSongEarlyEnabled ?? true;
        bool autoAdvanceEnabled = hierarchyOptions?.AutoAdvanceEnabled ?? false;
        int summaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(
            hierarchyOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs);
        int scoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(
            hierarchyOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        IReadOnlyList<Guid>? distinctTrackIds = playlistTrackIds is { Count: > 0 }
            ? playlistTrackIds.Distinct().ToArray()
            : null;
        string hostToken = SecurityGuards.GenerateHostToken();
        string hash = SecurityGuards.HashHostToken(hostToken);
        string displayToken = SecurityGuards.GenerateHostToken();
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string code = GameGroupNames.GenerateRoomCode();
            InMemoryRoomEntry entry = new()
            {
                RoomCode = code,
                HostUserId = hostUserId,
                HostTokenHash = hash,
                DisplayTokenHash = displayTokenHash,
                TotalRounds = clamped,
                SongsPerRound = clampedSongsPerRound,
                ScoringMode = scoringMode,
                EndSongEarlyEnabled = endSongEarlyEnabled,
                AutoAdvanceEnabled = autoAdvanceEnabled,
                SummaryDurationMs = summaryDurationMs,
                ScoreboardRevealIntervalMs = scoreboardRevealIntervalMs,
                OwnerInstanceId = ownerInstanceId,
                ProviderType = normalizedProvider,
                ExternalPlaylistId = normalizedPlaylistId,
                PlaylistTrackIds = distinctTrackIds,
                PlaylistTracks = hierarchyOptions?.ResolvedTracks is { Count: > 0 } ? [.. hierarchyOptions.ResolvedTracks] : null
            };

            if (hierarchyOptions?.RoundPlans is { Count: > 0 } plans)
            {
                foreach (RoomRoundPlanSpec plan in plans)
                {
                    entry.RoundPlans[plan.GameRoundNumber] = plan;
                }
            }

            if (database.Rooms.TryAdd(code, entry))
            {
                return Task.FromResult(new CreateRoomResultDto(code, hostToken, displayToken));
            }
        }

        throw new InvalidOperationException("Failed to allocate a unique room code.");
    }
}
