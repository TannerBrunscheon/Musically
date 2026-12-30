using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Npgsql;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.Postgres;

public sealed class PostgresRoomCreationStore(NpgsqlDataSource dataSource) : IRoomCreationStore
{
    public async Task<CreateRoomResultDto> CreateRoomAsync(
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
        string sanitizedHostName = RoomInputGuards.NormalizeDisplayName(hostName, "Host");
        int clampedRounds = RoomDomainRules.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = RoomDomainRules.ClampSongsPerRound(hierarchyOptions?.SongsPerRound ?? 1);
        ScoringMode scoringMode = hierarchyOptions?.ScoringMode ?? ScoringMode.Absolute;
        bool endSongEarlyEnabled = hierarchyOptions?.EndSongEarlyEnabled ?? true;
        bool autoAdvanceEnabled = hierarchyOptions?.AutoAdvanceEnabled ?? false;
        int summaryDurationMs = RoomOptionsNormalizer.ClampSummaryDurationMs(
            hierarchyOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs);
        int scoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(
            hierarchyOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        Guid[]? playlistArray = playlistTrackIds is { Count: > 0 }
            ? playlistTrackIds.Distinct().ToArray()
            : null;
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        string displayToken = SecurityGuards.GenerateHostToken();
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);

        const string insertSql = """
            INSERT INTO rooms (
                room_code, host_user_id, host_name, host_token_hash, display_token_hash, status,
                current_round_number, total_rounds, songs_per_round, scoring_mode,
                current_game_round_number, current_song_number,
                owner_instance_id, heartbeat_utc,
                provider_type, external_playlist_id, playlist_track_ids,
                end_song_early_enabled, auto_advance_enabled, summary_duration_ms, scoreboard_reveal_interval_ms
            ) VALUES (
                @RoomCode, @HostUserId, @HostName, @HostTokenHash, @DisplayTokenHash, @Status,
                0, @TotalRounds, @SongsPerRound, @ScoringMode,
                0, 0,
                @OwnerInstanceId, now(),
                @ProviderType, @ExternalPlaylistId, @PlaylistTrackIds,
                @EndSongEarlyEnabled, @AutoAdvanceEnabled, @SummaryDurationMs, @ScoreboardRevealIntervalMs
            )
            ON CONFLICT (room_code) DO NOTHING
            RETURNING room_code;
            """;

        const string insertRoundConfigSql = """
            INSERT INTO game_round_configs (
                room_code, game_round_number, provider_type, external_playlist_id,
                playlist_name, configured_songs_count, effective_songs_count,
                is_capped_to_playlist, playlist_track_ids, queued_track_ids,
                is_theme_round, secret_theme_answer, theme_reveal_timing, theme_reward_type, song_duration_seconds_override
            ) VALUES (
                @RoomCode, @GameRoundNumber, @ProviderType, @ExternalPlaylistId,
                @PlaylistName, @ConfiguredSongsCount, @EffectiveSongsCount,
                @IsCappedToPlaylist, @PlaylistTrackIds, @QueuedTrackIds,
                @IsThemeRound, @SecretThemeAnswer, @ThemeRevealTiming, @ThemeRewardType, @SongDurationSecondsOverride
            );
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string roomCode = RoomDomainRules.GenerateRoomCode();
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
            string? inserted = await connection.ExecuteScalarAsync<string?>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        RoomCode = roomCode,
                        HostUserId = hostUserId,
                        HostName = sanitizedHostName,
                        HostTokenHash = hostTokenHash,
                        DisplayTokenHash = displayTokenHash,
                        Status = nameof(RoomStatus.Lobby),
                        TotalRounds = clampedRounds,
                        SongsPerRound = clampedSongsPerRound,
                        ScoringMode = scoringMode.ToString(),
                        OwnerInstanceId = ownerInstanceId,
                        ProviderType = normalizedProvider,
                        ExternalPlaylistId = normalizedPlaylistId,
                        PlaylistTrackIds = playlistArray,
                        EndSongEarlyEnabled = endSongEarlyEnabled,
                        AutoAdvanceEnabled = autoAdvanceEnabled,
                        SummaryDurationMs = summaryDurationMs,
                        ScoreboardRevealIntervalMs = scoreboardRevealIntervalMs
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            if (!string.IsNullOrEmpty(inserted))
            {
                if (hierarchyOptions?.RoundPlans is { Count: > 0 } roundPlans)
                {
                    foreach (RoomRoundPlanSpec plan in roundPlans)
                    {
                        Guid[]? planTracks = plan.PlaylistTrackIds is { Count: > 0 }
                            ? plan.PlaylistTrackIds.Distinct().ToArray()
                            : null;
                        Guid[]? queuedTracks = plan.QueuedTrackIds is { Count: > 0 }
                            ? plan.QueuedTrackIds.ToArray()
                            : null;
                        await connection.ExecuteAsync(
                            new CommandDefinition(
                                insertRoundConfigSql,
                                new
                                {
                                    RoomCode = inserted,
                                    plan.GameRoundNumber,
                                    ProviderType = string.IsNullOrWhiteSpace(plan.ProviderType)
                                        ? normalizedProvider
                                        : plan.ProviderType.Trim().ToLowerInvariant(),
                                    ExternalPlaylistId = string.IsNullOrWhiteSpace(plan.ExternalPlaylistId)
                                        ? null
                                        : plan.ExternalPlaylistId.Trim(),
                                    PlaylistName = string.IsNullOrWhiteSpace(plan.PlaylistName)
                                        ? null
                                        : plan.PlaylistName.Trim(),
                                    plan.ConfiguredSongsCount,
                                    plan.EffectiveSongsCount,
                                    plan.IsCappedToPlaylist,
                                    PlaylistTrackIds = planTracks,
                                    QueuedTrackIds = queuedTracks,
                                    plan.IsThemeRound,
                                    SecretThemeAnswer = string.IsNullOrWhiteSpace(plan.SecretThemeAnswer)
                                        ? null
                                        : plan.SecretThemeAnswer.Trim(),
                                    ThemeRevealTiming = plan.ThemeRevealTimingOverride.HasValue
                                        ? (int)plan.ThemeRevealTimingOverride.Value
                                        : (int?)null,
                                    ThemeRewardType = plan.ThemeRewardTypeOverride.HasValue
                                        ? (int)plan.ThemeRewardTypeOverride.Value
                                        : (int?)null,
                                    plan.SongDurationSecondsOverride
                                },
                                transaction: transaction,
                                cancellationToken: cancellationToken));
                    }
                }

                await transaction.CommitAsync(cancellationToken);
                return new CreateRoomResultDto(inserted, hostToken, displayToken);
            }

            await transaction.RollbackAsync(cancellationToken);
        }

        throw new InvalidOperationException("Failed to allocate a unique room code.");
    }
}
