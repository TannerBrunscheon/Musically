using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

public sealed record RoomCreatedEvent(
    Guid HostUserId,
    string HostName,
    string HostTokenHash,
    int TotalRounds,
    int SongsPerRound,
    ScoringMode ScoringMode,
    string? DisplayToken,
    string? DisplayTokenHash,
    string ProviderType,
    string? ExternalPlaylistId,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    bool AutoAdvanceEnabled,
    int SummaryDurationMs,
    bool EndSongEarlyEnabled,
    int ScoreboardRevealIntervalMs,
    IReadOnlyList<RoomRoundPlanSpec> RoundPlans,
    IReadOnlyList<SelectedTrack>? InitialTracks = null);

public sealed record HostJoinedEvent(
    Guid HostUserId,
    string HostTokenHash);

public sealed record HostTokenRecoveredEvent(
    Guid HostUserId,
    string NewHostTokenHash);

public sealed record DisplayTokenRotatedEvent(
    string? PlainDisplayToken,
    string DisplayTokenHash);

public sealed record DisplayJoinedEvent;

public sealed record PlayerJoinedEvent(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int InitialTotalScore);

public sealed record PlayerClaimedEvent(
    string PlayerSessionId,
    Guid UserId);

public sealed record PlayerDisconnectedEvent(
    string PlayerSessionId);

public sealed record HostOrDisplayDisconnectedEvent(
    bool IsHost,
    bool EnteredPlayingGrace);

public sealed record GameFinishedEvent(
    Guid HostUserId);
