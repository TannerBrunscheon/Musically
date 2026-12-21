using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Raffles;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Serializable snapshot of the active round configuration inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRoundConfigSnapshot(
    Guid RoundId,
    int RoundNumber,
    Guid TrackId,
    string ProviderType,
    string PlaybackUri,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs,
    int RevealSeed,
    int GameRoundNumber,
    int SongNumber,
    int? ReleaseYear = null);

/// <summary>
/// [Layer 0] Serializable snapshot of a room player inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomPlayerSnapshot(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int TotalScore,
    int CurrentRoundScore,
    int CurrentSongScore,
    int? LastSongPoints,
    bool IsConnected,
    DateTimeOffset LastSeenUtc,
    Dictionary<int, int> RoundScoresByRound);

/// <summary>
/// [Layer 0] Serializable snapshot of a configured game round plan inside <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRoundPlanSnapshot(
    RoomRoundPlanSpec Spec,
    int PlayedSongsCount,
    bool IsCompleted);

/// <summary>
/// [Layer 0] Serializable checkpoint capturing complete room state at a sequence cursor for fast recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoomRuntimeSnapshot(
    string RoomCode,
    Guid HostUserId,
    string HostName,
    string HostTokenHash,
    string? DisplayTokenHash,
    int TotalRounds,
    int SongsPerRound,
    RoomOptionsDto Options,
    string ProviderType,
    string? ExternalPlaylistId,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    DateTimeOffset CreatedAtUtc,
    RoomStatus Status,
    int CurrentRoundNumber,
    int CurrentGameRoundNumber,
    int CurrentSongNumber,
    RoomRoundConfigSnapshot? CurrentRound,
    SummaryDetailsDto? LastSummaryDetails,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? PausedAtUtc,
    long PausedDurationMs,
    long DriftAdjustmentMs,
    int LastKnownAudioOffsetMs,
    DateTimeOffset? LastHostHeartbeatUtc,
    DateTimeOffset? HostDisconnectedAtUtc,
    DateTimeOffset LastHeartbeatPersistedUtc,
    bool RoundEndDispatched,
    DateTimeOffset? RoundSummaryEnteredAtUtc,
    bool ScoreboardRevealCompleted,
    DateTimeOffset? ScoreboardRevealCompletedAtUtc,
    int[] RevealedTitleIndices,
    int[] RevealedArtistIndices,
    RoomPlayerSnapshot[] Players,
    RoundSolveRecord[] SolvedTitlePlayers,
    RoundSolveRecord[] SolvedArtistPlayers,
    Dictionary<string, DateTimeOffset> WrongGuessLastAttemptUtc,
    string[] KickedSessionIds,
    Guid[] KickedUserIds,
    RoomRoundPlanSnapshot[] RoundPlans,
    SelectedTrack[] TrackMetadata,
    DateTimeOffset? LastActivityUtc = null,
    int SongsPlayed = 0,
    DateTimeOffset? LastHostConnectionLostUtc = null,
    Dictionary<string, int>? GuessAttemptsBySessionId = null,
    string[]? PassedSessionIds = null,
    int? RevealedStepIndex = null,
    int? TotalRevealSteps = null,
    DateTimeOffset? LastRevealStepAdvancedAtUtc = null,
    bool? ShowJoinQrOverlay = null,
    RoomRaffleSnapshot? Raffles = null)
{
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// [Layer 0] Backward-compatible snapshot of event-sourced drink raffle tickets, exclusions, and active draw.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Serializable room raffle snapshot")]
public sealed record RoomRaffleSnapshot(
    RaffleTicketEntry[] Tickets,
    int NextTicketNumber,
    Guid[] ExcludedPlayerIds,
    Guid[] ExcludedTeamIds,
    string[] MintedSongKeys,
    RaffleActiveDrawState? ActiveDraw);

/// <summary>
/// [Layer 0] Snapshot serializer, capturer, and restorer mapping between <see cref="RoomRuntimeState"/> and <see cref="RoomRuntimeSnapshot"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Room runtime snapshot mapper & codec")]
public static class RoomSnapshotMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static RoomRuntimeSnapshot Capture(RoomRuntimeState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        RoomRoundConfigSnapshot? currentRound = state.CurrentRound is { } r
            ? new RoomRoundConfigSnapshot(
                r.RoundId,
                r.RoundNumber,
                r.TrackId,
                r.ProviderType,
                r.PlaybackUri,
                r.RawTitle,
                r.CleanTitle,
                r.ArtistName,
                r.AlbumArtUrl,
                r.StartOffsetMs,
                r.DurationMs,
                r.RevealSeed,
                r.GameRoundNumber,
                r.SongNumber,
                r.ReleaseYear)
            : null;

        RoomPlayerSnapshot[] players = state.PlayersBySessionId.Values
            .Select(p => new RoomPlayerSnapshot(
                p.PlayerSessionId,
                p.PublicPlayerId,
                p.UserId,
                p.DisplayName,
                p.TotalScore,
                p.CurrentRoundScore,
                p.CurrentSongScore,
                p.LastSongPoints,
                p.IsConnected,
                p.LastSeenUtc,
                new Dictionary<int, int>(p.RoundScoresByRound)))
            .ToArray();

        RoomRoundPlanSnapshot[] plans = state.RoundPlans
            .Select(p => new RoomRoundPlanSnapshot(p.ToSpec(), p.PlayedSongsCount, p.IsCompleted))
            .ToArray();

        return new RoomRuntimeSnapshot(
            state.RoomCode,
            state.HostUserId,
            state.HostName,
            state.HostTokenHash,
            state.DisplayTokenHash,
            state.TotalRounds,
            state.SongsPerRound,
            state.Options,
            state.ProviderType,
            state.ExternalPlaylistId,
            state.PlaylistTrackIds is not null ? [.. state.PlaylistTrackIds] : null,
            state.CreatedAtUtc,
            state.Status,
            state.CurrentRoundNumber,
            state.CurrentGameRoundNumber,
            state.CurrentSongNumber,
            currentRound,
            state.LastSummaryDetails,
            state.StartedAtUtc,
            state.PausedAtUtc,
            state.PausedDurationMs,
            state.DriftAdjustmentMs,
            state.LastKnownAudioOffsetMs,
            state.LastHostHeartbeatUtc,
            state.HostDisconnectedAtUtc,
            state.LastHeartbeatPersistedUtc,
            state.RoundEndDispatched,
            state.RoundSummaryEnteredAtUtc,
            state.ScoreboardRevealCompleted,
            state.ScoreboardRevealCompletedAtUtc,
            [.. state.RevealedIndices],
            [.. state.RevealedArtistIndices],
            players,
            [.. state.SolvedTitlePlayers.Values],
            [.. state.SolvedArtistPlayers.Values],
            new Dictionary<string, DateTimeOffset>(state.WrongGuessLastAttemptUtc, StringComparer.Ordinal),
            [.. state.KickedSessionIds],
            [.. state.KickedUserIds],
            plans,
            [.. state.TrackMetadataById.Values],
            state.LastActivityUtc,
            state.SongsPlayed,
            state.LastHostConnectionLostUtc,
            new Dictionary<string, int>(state.GuessAttemptsBySessionId, StringComparer.Ordinal),
            [.. state.PassedSessionIds],
            state.RevealedStepIndex,
            state.TotalRevealSteps,
            state.LastRevealStepAdvancedAtUtc,
            state.ShowJoinQrOverlay,
            new RoomRaffleSnapshot(
                [.. state.Raffles.Tickets],
                state.Raffles.NextTicketNumber,
                [.. state.Raffles.ExcludedPlayerIds],
                [.. state.Raffles.ExcludedTeamIds],
                [.. state.Raffles.MintedSongKeys],
                state.Raffles.ActiveDraw is { } draw
                    ? new RaffleActiveDrawState
                    {
                        DrawId = draw.DrawId,
                        Status = draw.Status,
                        WinningTicketNumber = draw.WinningTicketNumber,
                        EligibleTicketCount = draw.EligibleTicketCount,
                        EligiblePlayerCount = draw.EligiblePlayerCount,
                        SpinDurationMs = draw.SpinDurationMs,
                        SpinSeed = draw.SpinSeed,
                        StartedAtUtc = draw.StartedAtUtc
                    }
                    : null));
    }

    public static string Serialize(RoomRuntimeSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, JsonOptions);

    public static RoomRuntimeSnapshot Deserialize(
        string snapshotJson,
        int schemaVersion = RoomRuntimeSnapshot.CurrentSchemaVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotJson);
        string upgradedJson = UpgradeSnapshotPayload(schemaVersion, snapshotJson);
        return JsonSerializer.Deserialize<RoomRuntimeSnapshot>(upgradedJson, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize room runtime snapshot.");
    }

    internal static string UpgradeSnapshotPayload(int schemaVersion, string snapshotJson)
    {
        if (schemaVersion < 1 || schemaVersion > RoomRuntimeSnapshot.CurrentSchemaVersion)
        {
            throw new NotSupportedException(
                $"Unsupported room snapshot schema version '{schemaVersion}'. Current version is '{RoomRuntimeSnapshot.CurrentSchemaVersion}'.");
        }

        string currentJson = snapshotJson;
        for (int version = schemaVersion; version < RoomRuntimeSnapshot.CurrentSchemaVersion; version++)
        {
            currentJson = version switch
            {
                1 => UpgradeV1SnapshotPayload(currentJson),
                _ => throw new NotSupportedException($"Missing snapshot upcaster from schema v{version} to v{version + 1}.")
            };
        }

        return currentJson;
    }

    private static string UpgradeV1SnapshotPayload(string snapshotJson)
    {
        // v1 room snapshots (and nested PlayerSummaryDto previews) used the legacy
        // round-points JSON key. Rewrite it to "lastSongPoints" recursively so
        // pre-rename persisted snapshots hydrate with LastSongPoints intact.
        const string legacyKey = "last" + "RoundPoints";
        JsonNode? root = JsonNode.Parse(snapshotJson);
        RenameLegacyPointsKey(root, legacyKey);
        return root?.ToJsonString() ?? snapshotJson;
    }

    private static void RenameLegacyPointsKey(JsonNode? node, string legacyKey)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj.TryGetPropertyValue(legacyKey, out JsonNode? legacyValue))
                {
                    obj.Remove(legacyKey);
                    if (!obj.ContainsKey("lastSongPoints") || obj["lastSongPoints"] is null)
                    {
                        obj["lastSongPoints"] = legacyValue?.DeepClone();
                    }
                }

                foreach (KeyValuePair<string, JsonNode?> property in obj.ToArray())
                {
                    RenameLegacyPointsKey(property.Value, legacyKey);
                }

                break;

            case JsonArray array:
                foreach (JsonNode? item in array)
                {
                    RenameLegacyPointsKey(item, legacyKey);
                }

                break;
        }
    }

    public static RoomRuntimeState Restore(
        RoomRuntimeSnapshot snapshot,
        long snapshotSeq,
        IEnumerable<RoomEventEnvelope> tailEvents)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(tailEvents);

        RoomRuntimeState state = new(
            snapshot.RoomCode,
            snapshot.HostUserId,
            snapshot.HostName,
            snapshot.HostTokenHash,
            snapshot.TotalRounds,
            snapshot.SongsPerRound,
            createdAtUtc: snapshot.CreatedAtUtc,
            options: snapshot.Options)
        {
            DisplayTokenHash = snapshot.DisplayTokenHash,
            ProviderType = snapshot.ProviderType,
            ExternalPlaylistId = snapshot.ExternalPlaylistId,
            PlaylistTrackIds = snapshot.PlaylistTrackIds
        };

        foreach (RoomRoundPlanSnapshot planSnap in snapshot.RoundPlans.OrderBy(p => p.Spec.GameRoundNumber))
        {
            state.RoundPlans.Add(new RoomRoundPlanState
            {
                GameRoundNumber = planSnap.Spec.GameRoundNumber,
                ProviderType = planSnap.Spec.ProviderType,
                ExternalPlaylistId = planSnap.Spec.ExternalPlaylistId,
                PlaylistName = planSnap.Spec.PlaylistName,
                PlaylistTrackIds = planSnap.Spec.PlaylistTrackIds,
                QueuedTrackIds = planSnap.Spec.QueuedTrackIds is { Count: > 0 } ? [.. planSnap.Spec.QueuedTrackIds] : [],
                ConfiguredSongsCount = planSnap.Spec.ConfiguredSongsCount,
                EffectiveSongsCount = planSnap.Spec.EffectiveSongsCount,
                IsCappedToPlaylist = planSnap.Spec.IsCappedToPlaylist,
                PlayedSongsCount = planSnap.PlayedSongsCount,
                IsCompleted = planSnap.IsCompleted
            });
        }

        foreach (SelectedTrack track in snapshot.TrackMetadata)
        {
            state.TrackMetadataById[track.TrackId] = track;
        }

        foreach (string kickedSid in snapshot.KickedSessionIds)
        {
            state.KickedSessionIds.Add(kickedSid);
        }

        foreach (Guid kickedUid in snapshot.KickedUserIds)
        {
            state.KickedUserIds.Add(kickedUid);
        }

        if (snapshot.CurrentRound is { } roundSnap)
        {
            string cleanTitle = string.IsNullOrWhiteSpace(roundSnap.CleanTitle)
                ? TitleSanitizer.Sanitize(roundSnap.RawTitle)
                : roundSnap.CleanTitle;

            CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined(
                cleanTitle,
                roundSnap.ArtistName,
                roundSnap.DurationMs,
                new Random(roundSnap.RevealSeed),
                snapshot.Options.Reveals);

            RoomRoundConfig roundConfig = new(
                roundSnap.RoundId,
                roundSnap.RoundNumber,
                roundSnap.TrackId,
                roundSnap.ProviderType,
                roundSnap.PlaybackUri,
                roundSnap.RawTitle,
                cleanTitle,
                roundSnap.ArtistName,
                roundSnap.AlbumArtUrl,
                roundSnap.StartOffsetMs,
                roundSnap.DurationMs,
                roundSnap.RevealSeed,
                schedule.InitialTitleMask,
                schedule.InitialArtistMask,
                schedule,
                roundSnap.GameRoundNumber,
                roundSnap.SongNumber,
                roundSnap.ReleaseYear);

            state.HydrateRecoveredRound(roundConfig, snapshot.Status);
            ApplyScheduleMaskIndices(state, schedule, snapshot.RevealedTitleIndices, snapshot.RevealedArtistIndices);
        }
        else
        {
            state.HydrateRecoveredStatus(snapshot.Status);
            state.CurrentRoundNumber = snapshot.CurrentRoundNumber;
            state.CurrentGameRoundNumber = snapshot.CurrentGameRoundNumber;
            state.CurrentSongNumber = snapshot.CurrentSongNumber;
        }

        RestorePlayersAndTimings(state, snapshot);
        state.EventStream.RestoreSnapshotCursor(snapshotSeq);

        foreach (RoomEventEnvelope envelope in tailEvents)
        {
            if (envelope.Seq > snapshotSeq)
            {
                state.EventStream.ApplyReplayedEnvelope(state, envelope);
            }
        }

        return state;
    }

    private static void RestorePlayersAndTimings(RoomRuntimeState state, RoomRuntimeSnapshot snapshot)
    {
        foreach (RoomPlayerSnapshot p in snapshot.Players)
        {
            RoomPlayerState restored = new()
            {
                PlayerSessionId = p.PlayerSessionId,
                PublicPlayerId = p.PublicPlayerId,
                UserId = p.UserId,
                DisplayName = p.DisplayName,
                TotalScore = p.TotalScore,
                CurrentRoundScore = p.CurrentRoundScore,
                CurrentSongScore = p.CurrentSongScore,
                LastSongPoints = p.LastSongPoints,
                IsConnected = p.IsConnected,
                LastSeenUtc = p.LastSeenUtc
            };
            foreach ((int rNum, int rScore) in p.RoundScoresByRound)
            {
                restored.RoundScoresByRound[rNum] = rScore;
            }

            state.PlayersBySessionId[p.PlayerSessionId] = restored;
        }

        foreach (RoundSolveRecord solve in snapshot.SolvedTitlePlayers)
        {
            state.SolvedTitlePlayers[solve.PlayerSessionId] = solve;
        }

        foreach (RoundSolveRecord solve in snapshot.SolvedArtistPlayers)
        {
            state.SolvedArtistPlayers[solve.PlayerSessionId] = solve;
        }

        foreach ((string sid, DateTimeOffset ts) in snapshot.WrongGuessLastAttemptUtc)
        {
            state.WrongGuessLastAttemptUtc[sid] = ts;
        }

        if (snapshot.GuessAttemptsBySessionId is { Count: > 0 })
        {
            foreach ((string sid, int count) in snapshot.GuessAttemptsBySessionId)
            {
                state.GuessAttemptsBySessionId[sid] = count;
            }
        }

        if (snapshot.PassedSessionIds is { Length: > 0 })
        {
            foreach (string sid in snapshot.PassedSessionIds)
            {
                state.PassedSessionIds.Add(sid);
            }
        }

        state.LastSummaryDetails = snapshot.LastSummaryDetails;
        state.StartedAtUtc = snapshot.StartedAtUtc;
        state.PausedAtUtc = snapshot.PausedAtUtc;
        state.PausedDurationMs = snapshot.PausedDurationMs;
        state.DriftAdjustmentMs = snapshot.DriftAdjustmentMs;
        state.LastKnownAudioOffsetMs = snapshot.LastKnownAudioOffsetMs;
        state.LastHostHeartbeatUtc = snapshot.LastHostHeartbeatUtc;
        state.HostDisconnectedAtUtc = snapshot.HostDisconnectedAtUtc;
        state.LastHeartbeatPersistedUtc = snapshot.LastHeartbeatPersistedUtc;
        state.RoundEndDispatched = snapshot.RoundEndDispatched;
        state.RoundSummaryEnteredAtUtc = snapshot.RoundSummaryEnteredAtUtc;
        state.ScoreboardRevealCompleted = snapshot.ScoreboardRevealCompleted;
        state.ScoreboardRevealCompletedAtUtc = snapshot.ScoreboardRevealCompletedAtUtc;
        int fallbackTotalSteps = state.IsSummaryOrFinishedPhase
            ? ScoreCalculator.ComputeScoreboardRevealStepCount(snapshot.Players.Length)
            : 0;
        state.TotalRevealSteps = snapshot.TotalRevealSteps ?? fallbackTotalSteps;
        state.RevealedStepIndex = snapshot.RevealedStepIndex
            ?? (snapshot.ScoreboardRevealCompleted ? state.TotalRevealSteps : Math.Min(1, state.TotalRevealSteps));
        state.LastRevealStepAdvancedAtUtc = snapshot.LastRevealStepAdvancedAtUtc ?? snapshot.RoundSummaryEnteredAtUtc;
        state.ShowJoinQrOverlay = snapshot.ShowJoinQrOverlay ?? false;
        if (snapshot.Raffles is { } raffleSnap)
        {
            state.Raffles.Tickets.Clear();
            state.Raffles.Tickets.AddRange(raffleSnap.Tickets);
            state.Raffles.NextTicketNumber = Math.Max(1, raffleSnap.NextTicketNumber);
            state.Raffles.ExcludedPlayerIds.Clear();
            foreach (Guid pid in raffleSnap.ExcludedPlayerIds)
            {
                state.Raffles.ExcludedPlayerIds.Add(pid);
            }
            state.Raffles.ExcludedTeamIds.Clear();
            foreach (Guid tid in raffleSnap.ExcludedTeamIds)
            {
                state.Raffles.ExcludedTeamIds.Add(tid);
            }
            state.Raffles.MintedSongKeys.Clear();
            foreach (string key in raffleSnap.MintedSongKeys)
            {
                state.Raffles.MintedSongKeys.Add(key);
            }
            state.Raffles.ActiveDraw = raffleSnap.ActiveDraw;
        }
        state.LastActivityUtc = snapshot.LastActivityUtc ?? snapshot.LastHeartbeatPersistedUtc;
        state.SongsPlayed = snapshot.SongsPlayed;
        state.LastHostConnectionLostUtc = snapshot.LastHostConnectionLostUtc;
    }

    private static void ApplyScheduleMaskIndices(
        RoomRuntimeState state,
        CombinedRevealSchedule schedule,
        int[] revealedTitleIndices,
        int[] revealedArtistIndices)
    {
        if (revealedTitleIndices.Length == 0 && revealedArtistIndices.Length == 0)
        {
            return;
        }

        HashSet<int> titleSet = [.. revealedTitleIndices];
        HashSet<int> artistSet = [.. revealedArtistIndices];
        foreach (RevealStep step in schedule.Steps)
        {
            if (step.Target == RevealTarget.Title && titleSet.Contains(step.Index))
            {
                state.TryApplyReveal(RevealTarget.Title, step.Index, step.Char);
            }
            else if (step.Target == RevealTarget.Artist && artistSet.Contains(step.Index))
            {
                state.TryApplyReveal(RevealTarget.Artist, step.Index, step.Char);
            }
        }
    }
}
