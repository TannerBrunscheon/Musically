using Musically.API.Game;
using Musically.API.Contracts;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.InMemory;

internal static class InMemoryRoomSnapshotHelper
{
    public static RoomSyncSnapshotDto BuildSnapshot(
        InMemoryRoomEntry room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto>? topPlayers = null)
    {
        IReadOnlyList<PlayerSummaryDto> roster = topPlayers ?? RoomDomainRules.CapTopPlayers(
            room.Players.Values.Select(p =>
                new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue)));

        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = room.RoundPlans.Count > 0
            ? room.RoundPlans.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToArray()
            : null;

        IReadOnlyList<RoomRoundPlanDto>? planDtos = roundPlans is { Count: > 0 }
            ? roundPlans
                .Select(p => new RoomRoundPlanDto(
                    p.GameRoundNumber,
                    p.ProviderType,
                    p.ExternalPlaylistId,
                    p.PlaylistName,
                    p.ConfiguredSongsCount,
                    p.EffectiveSongsCount,
                    p.IsCappedToPlaylist,
                    PlayedSongsCount: 0,
                    IsCompleted: false))
                .ToArray()
            : null;

        return new RoomSyncSnapshotDto(
            room.RoomCode,
            room.Status,
            room.CurrentRoundNumber,
            room.TotalRounds,
            null,
            null,
            null,
            0,
            0,
            false,
            false,
            callerTotalScore,
            null,
            null,
            null,
            null,
            roster,
            GameRoundNumber: room.CurrentGameRoundNumber,
            SongsPerRound: room.SongsPerRound,
            SongNumber: room.CurrentSongNumber,
            EffectiveSongsInRound: roundPlans?.FirstOrDefault()?.EffectiveSongsCount ?? room.SongsPerRound,
            RoundPlaylistName: roundPlans?.FirstOrDefault()?.PlaylistName,
            ScoringMode: room.ScoringMode,
            RoundPlans: planDtos,
            RoomOptions: new RoomOptionsDto(
                Scoring: new ScoringRulesDto(ScoringMode: room.ScoringMode),
                Reveals: new RevealRulesDto(),
                Matching: new MatchingRulesDto(),
                Pacing: new PacingRulesDto(
                    EndSongEarlyMode: room.EndSongEarlyEnabled ? EndSongEarlyMode.AllSolved : EndSongEarlyMode.Off),
                AutoAdvanceEnabled: room.AutoAdvanceEnabled,
                SummaryDurationMs: room.SummaryDurationMs,
                ScoreboardRevealIntervalMs: room.ScoreboardRevealIntervalMs));
    }
}
