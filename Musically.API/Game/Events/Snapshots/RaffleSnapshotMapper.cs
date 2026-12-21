using Musically.API.Game.Engine;
using Musically.API.Game.Raffles;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Snapshot capture and restore helper for <see cref="RoomRaffleState"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Raffle snapshot mapper")]
public static class RaffleSnapshotMapper
{
    public static RoomRaffleSnapshot Capture(RoomRuntimeState state) =>
        new(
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
                : null);

    public static void Restore(RoomRuntimeState state, RoomRaffleSnapshot? raffleSnap)
    {
        if (raffleSnap is null)
        {
            return;
        }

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
}
