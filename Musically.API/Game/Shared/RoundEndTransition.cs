using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Raffles;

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

        // Always show RoundSummary at the end of a round (including the final round) so
        // the final round podium plays before advancing to Finished Overall Standings (#57).
        RoomStatus nextStatus = hasMoreSongsInRound
            ? RoomStatus.SongSummary
            : RoomStatus.RoundSummary;

        state.RecordAndApplyEvent(
            new RoundCompletedEvent(round.RoundId, activeRound, round.SongNumber, nextStatus, countAsPlayedSong),
            nowUtc);

        IReadOnlyList<MintedRaffleTicketRecord> mintedTickets =
            RaffleDecisions.MintTicketsForCompletedSong(state, round.RoundId, activeRound, round.SongNumber, nowUtc);

        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = state.BuildPlayerScoreSnapshots(activeRound);
        SummaryDetailsDto summary = state.LastSummaryDetails!;

        return new EndRoundTickAction(
            round.RoundId,
            round.CleanTitle,
            round.ArtistName,
            round.AlbumArtUrl,
            summary,
            IsGameFinished: false,
            state.TotalRounds,
            snapshots,
            mintedTickets);
    }
}
