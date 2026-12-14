using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Musically.API.Contracts.Replay;
using Musically.API.Game.Replay;
using Musically.API.Gateways;

namespace Musically.API.Controllers;

/// <summary>
/// Anonymous post-game Game Tape Replay endpoints accessible strictly after a room finishes.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/rooms")]
public sealed class RoomsReplayController(RoomReplayService replayService) : ControllerBase
{
    [HttpGet("{roomCode}/replay")]
    [ProducesResponseType(typeof(GameTapeReplayDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetReplayAsync(
        string roomCode,
        CancellationToken cancellationToken = default) =>
        await replayService.GetReplayAsync(roomCode, cancellationToken) switch
        {
            GameTapeReplayDto replay => Ok(replay),
            ReplayRoomNotFound => NotFound(new
            {
                error = "room_not_found",
                message = "Room was not found."
            }),
            ReplayRoomNotFinished active => Conflict(new
            {
                error = "room_not_finished",
                status = active.Status.ToString(),
                message = "Game replay is only available after the room finishes."
            }),
            ReplayDataUnavailable => NotFound(new
            {
                error = "replay_not_available",
                message = "Replay timeline is unavailable for this room."
            })
        };
}
