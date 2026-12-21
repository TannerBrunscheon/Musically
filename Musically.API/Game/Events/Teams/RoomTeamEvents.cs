using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Emitted when the Host updates single-game Match / Event Settings in Lobby.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record MatchSettingsUpdatedEvent(
    MatchEventSettingsDto MatchSettings,
    bool ClearTeams = false);

/// <summary>
/// [Layer 0] Emitted when a player creates a new ephemeral team in a room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record TeamCreatedEvent(
    Guid TeamId,
    string Name,
    string TeamCode,
    string CreatorPlayerSessionId);

/// <summary>
/// [Layer 0] Emitted when a player joins an existing team in a room.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerJoinedTeamEvent(
    string PlayerSessionId,
    Guid TeamId,
    Guid? PreviousTeamId = null);

/// <summary>
/// [Layer 0] Emitted when a player leaves their team to play solo (or switches away).
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerLeftTeamEvent(
    string PlayerSessionId,
    Guid PreviousTeamId,
    bool TeamRemovedIfEmpty = false);

/// <summary>
/// [Layer 0] Emitted when a teammate renames their team while in the Lobby.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record TeamRenamedEvent(
    Guid TeamId,
    string NewName);
