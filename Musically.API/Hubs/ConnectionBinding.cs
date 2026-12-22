using Musically.API.Game;

namespace Musically.API.Hubs;

/// <summary>
/// Immutable node-local SignalR transport connection binding (<c>connectionId -&gt; RoomCode, Role, PlayerSessionId</c>).
/// </summary>
public sealed record ConnectionBinding(
    string RoomCode,
    ConnectionRole Role,
    string? PlayerSessionId,
    Guid? PublicPlayerId = null);
