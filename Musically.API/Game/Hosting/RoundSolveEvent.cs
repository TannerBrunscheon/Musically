using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Represents an in-memory round solve event queued for asynchronous batch persistence.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundSolveEvent(
	Guid RoundId,
	string RoomCode,
	int RoundNumber,
	string PlayerSessionId,
	Guid? UserId,
	string DisplayName,
	int SolveTimeMs,
	int PointsAwarded,
	int AuthoritativeTotalScore,
	DateTimeOffset SolvedAtUtc,
	string SolveTarget = RevealTargetWire.Title)
{
	/// <summary>
	/// Returns a copy with normalized uppercase room code, lowercase UUIDv4 player session ID, and canonical solve target.
	/// </summary>
	public RoundSolveEvent Normalized() =>
		this with
		{
			RoomCode = GameGroupNames.NormalizeRoomCode(RoomCode),
			PlayerSessionId = PlayerSessionId.Trim().ToLowerInvariant(),
			DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? "Player" : DisplayName.Trim(),
			SolveTarget = RevealTargetWire.FromWire(SolveTarget).ToWire()
		};
}
