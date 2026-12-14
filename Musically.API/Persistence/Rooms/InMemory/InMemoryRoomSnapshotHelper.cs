using Musically.API.Game;
using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.InMemory;

internal static class InMemoryRoomSnapshotHelper
{
    public static RoomMusicSourceMetadata ToMusicSource(InMemoryRoomEntry room)
    {
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = room.RoundPlans.Count > 0
            ? room.RoundPlans.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToArray()
            : null;

        return new RoomMusicSourceMetadata(
            room.ProviderType,
            room.ExternalPlaylistId,
            room.PlaylistTrackIds,
            room.SongsPerRound,
            room.ScoringMode,
            roundPlans,
            room.DisplayTokenHash,
            room.EndSongEarlyEnabled,
            room.AutoAdvanceEnabled,
            room.SummaryDurationMs,
            room.ScoreboardRevealIntervalMs);
    }

    public static RoomSyncSnapshotDto BuildSnapshot(
        InMemoryRoomEntry room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto>? topPlayers = null)
    {
        IReadOnlyList<PlayerSummaryDto> roster = topPlayers ?? GameGroupNames.CapTopPlayers(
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
                room.ScoringMode,
                room.EndSongEarlyEnabled,
                room.AutoAdvanceEnabled,
                room.SummaryDurationMs,
                room.ScoreboardRevealIntervalMs));
    }
}
