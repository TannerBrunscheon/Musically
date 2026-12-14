using Musically.API.Game.Engine;
using Musically.API.Security;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Stateless shared host user ID and token hash verification helper.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public static class HostAuthorization
{
    public static void VerifyHostCredentials(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.HostUserId != hostUserId || !SecurityGuards.VerifyHostToken(hostToken, state.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }
    }
}
