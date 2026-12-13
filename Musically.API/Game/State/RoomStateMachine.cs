using Musically.API.Contracts;

namespace Musically.API.Game;

/// <summary>
/// Explicit Finite State Machine transition table governing <see cref="RoomStatus"/> lifecycle progression.
/// </summary>
public static class RoomStateMachine
{
    public static readonly IReadOnlyDictionary<RoomStatus, IReadOnlyList<RoomStatus>> AllowedTransitions =
        new Dictionary<RoomStatus, IReadOnlyList<RoomStatus>>
        {
            [RoomStatus.Lobby] = [RoomStatus.Buffering],
            [RoomStatus.Buffering] = [RoomStatus.Playing, RoomStatus.SongSummary, RoomStatus.RoundSummary, RoomStatus.Finished],
            [RoomStatus.Playing] = [RoomStatus.Paused, RoomStatus.SongSummary, RoomStatus.RoundSummary, RoomStatus.Finished],
            [RoomStatus.Paused] = [RoomStatus.Playing, RoomStatus.SongSummary, RoomStatus.RoundSummary, RoomStatus.Finished],
            [RoomStatus.SongSummary] = [RoomStatus.Buffering, RoomStatus.RoundSummary, RoomStatus.Finished],
            [RoomStatus.RoundSummary] = [RoomStatus.Buffering, RoomStatus.Finished],
            [RoomStatus.Finished] = []
        };

    public static bool CanTransition(RoomStatus from, RoomStatus to) =>
        AllowedTransitions.TryGetValue(from, out IReadOnlyList<RoomStatus>? allowed) &&
        allowed.Contains(to);

    public static void ValidateTransition(RoomStatus from, RoomStatus to, string operation)
    {
        if (!CanTransition(from, to))
        {
            throw new InvalidOperationException($"Cannot {operation} while room status is {from}.");
        }
    }
}
