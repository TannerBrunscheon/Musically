using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Shared pure transition helper completing an active song round into song summary, round summary, or finished game state.
/// </summary>
[EngineLayer(EngineTier.Shared)]
internal static class RoundEndTransition
{
    public static EndRoundTickAction TransitionToRoundSummary(
        RoomRuntimeState state,
        RoomRoundConfig round,
        DateTimeOffset nowUtc,
        bool countAsPlayedSong = true)
    {
        int activeRound = Math.Max(1, round.GameRoundNumber);
        int effectiveSongsInRound = state.GetEffectiveSongsInRound(activeRound);
        bool hasMoreSongsInRound = round.SongNumber < effectiveSongsInRound;
        bool hasMoreGameRounds = activeRound < state.TotalRounds;
        bool isGameFinished = !hasMoreSongsInRound && !hasMoreGameRounds;

        RoomStatus nextStatus = hasMoreSongsInRound
            ? RoomStatus.SongSummary
            : (isGameFinished ? RoomStatus.Finished : RoomStatus.RoundSummary);

        state.RecordAndApplyEvent(
            new RoundCompletedEvent(round.RoundId, activeRound, round.SongNumber, nextStatus, countAsPlayedSong),
            nowUtc);

        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = state.BuildPlayerScoreSnapshots(activeRound);
        SummaryDetailsDto summary = state.LastSummaryDetails!;
        IReadOnlyList<PlayerSummaryDto> legacyTop15 = state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries);

        return new EndRoundTickAction(
            round.RoundId,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            summary,
            isGameFinished,
            state.TotalRounds,
            snapshots,
            legacyTop15);
    }
}
