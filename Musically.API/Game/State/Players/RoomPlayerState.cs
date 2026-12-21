using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Per-player mutable state within a room, keyed in memory by secret lowercase playerSessionId
/// while exposing only <see cref="PublicPlayerId"/> to clients.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed class RoomPlayerState
{
    public required string PlayerSessionId { get; init; }
    public required Guid PublicPlayerId { get; init; }
    public Guid? UserId { get; set; }
    public Guid? TeamId { get; set; }
    public required string DisplayName { get; set; }
    public int TotalScore { get; set; }
    public int CurrentRoundScore { get; set; }
    public int CurrentSongScore { get; set; }
    public int? LastSongPoints { get; set; }
    public bool IsConnected { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public HashSet<string> ConnectionIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, int> RoundScoresByRound { get; } = [];
    public Dictionary<int, int> ThemeBonusByRound { get; } = [];

    public bool IsRegistered => UserId.HasValue;

    public PlayerSummaryDto ToSummaryDto() =>
        new(PublicPlayerId, DisplayName, TotalScore, LastSongPoints, IsRegistered);
}
