using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] In-memory state for an ephemeral per-room team in <see cref="CompetitionFormat.Teams"/> mode.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Per-room ephemeral team state")]
public sealed class RoomTeamState
{
    public required Guid TeamId { get; init; }
    public required string Name { get; set; }
    public required string TeamCode { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>
    /// Finalized per-song max score keyed by <c>gameRoundNumber:songNumber</c>.
    /// </summary>
    public Dictionary<string, int> SongScoresByKey { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Sum of <see cref="ScoreAdjustedEvent"/> deltas applied to active members in each game round.
    /// </summary>
    public Dictionary<int, int> RoundAdjustmentsByRound { get; } = [];

    /// <summary>
    /// Finalized round total scores (sum of per-song maxes + adjustments, clamped &gt;= 0).
    /// </summary>
    public Dictionary<int, int> RoundTotalsByRound { get; } = [];
    public Dictionary<int, int> ThemeBonusByRound { get; } = [];

    public static string SongKey(int gameRoundNumber, int songNumber) =>
        $"{Math.Max(1, gameRoundNumber)}:{Math.Max(1, songNumber)}";

    public RoomTeamDto ToDto(IReadOnlyList<Guid> memberPlayerIds) =>
        new(TeamId, Name, TeamCode, memberPlayerIds.Count, memberPlayerIds);
}
