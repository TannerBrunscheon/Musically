using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Causal event recorded when a new room is initialized.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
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

/// <summary>
/// [Layer 0] Causal event recorded when the host joins or rebinds to the room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record HostJoinedEvent(
    Guid HostUserId,
    string HostTokenHash);

/// <summary>
/// [Layer 0] Causal event recorded when the host rotates/recovers their host token.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record HostTokenRecoveredEvent(
    Guid HostUserId,
    string NewHostTokenHash);

/// <summary>
/// [Layer 0] Causal event recorded when the Stage display token is rotated.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record DisplayTokenRotatedEvent(
    string? PlainDisplayToken,
    string DisplayTokenHash);

/// <summary>
/// [Layer 0] Causal event recorded when a Stage display joins the room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record DisplayJoinedEvent;

/// <summary>
/// [Layer 0] Causal event recorded when a player joins or rejoins the room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerJoinedEvent(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int InitialTotalScore);

/// <summary>
/// [Layer 0] Causal event recorded when a guest player session is claimed by a registered user.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerClaimedEvent(
    string PlayerSessionId,
    Guid UserId);

/// <summary>
/// [Layer 0] Causal event recorded when a player connection disconnects.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerDisconnectedEvent(
    string PlayerSessionId);

/// <summary>
/// [Layer 0] Causal event recorded when a host or Stage display connection disconnects.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record HostOrDisplayDisconnectedEvent(
    bool IsHost,
    bool EnteredPlayingGrace);

/// <summary>
/// [Layer 0] Causal event recorded when the host ends the game.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record GameFinishedEvent(
    Guid HostUserId);
