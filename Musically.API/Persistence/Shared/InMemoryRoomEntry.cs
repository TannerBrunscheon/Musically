using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.Shared;

internal sealed class InMemoryRoomEntry
{
    public required string RoomCode { get; init; }
    public required Guid HostUserId { get; set; }
    public required string HostTokenHash { get; set; }
    public string? DisplayTokenHash { get; set; }
    public required int TotalRounds { get; init; }
    public int SongsPerRound { get; set; } = 1;
    public ScoringMode ScoringMode { get; set; } = ScoringMode.Absolute;
    public bool EndSongEarlyEnabled { get; set; } = true;
    public bool AutoAdvanceEnabled { get; set; }
    public int SummaryDurationMs { get; set; } = RoomRuntimeState.DefaultSummaryDurationMs;
    public int ScoreboardRevealIntervalMs { get; set; } = ScoreCalculator.DefaultRevealStepIntervalMs;
    public string OwnerInstanceId { get; set; } = string.Empty;
    public string ProviderType { get; init; } = "local";
    public string? ExternalPlaylistId { get; init; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; init; }
    public IReadOnlyList<SelectedTrack>? PlaylistTracks { get; init; }
    public Dictionary<int, RoomRoundPlanSpec> RoundPlans { get; } = [];
    public RoomStatus Status { get; set; } = RoomStatus.Lobby;
    public int CurrentRoundNumber { get; set; }
    public int CurrentGameRoundNumber { get; set; }
    public int CurrentSongNumber { get; set; }
    public DateTimeOffset HeartbeatUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<Guid> UsedTrackIds { get; } = [];
    public ConcurrentDictionary<string, bool> PlayerConnections { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, InMemoryPlayerEntry> Players { get; } = new(StringComparer.Ordinal);
    public HashSet<string> KickedSessionIds { get; } = new(StringComparer.Ordinal);
    public HashSet<Guid> KickedUserIds { get; } = [];
}
