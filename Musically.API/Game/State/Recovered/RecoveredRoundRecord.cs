using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Recovered active-round record hydrated during abandoned-room recovery.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RecoveredRoundRecord(
    [property: Id(0)] Guid RoundId,
    [property: Id(1)] int RoundNumber,
    [property: Id(2)] int RevealSeed,
    [property: Id(3)] DateTimeOffset? StartedAtUtc,
    [property: Id(4)] DateTimeOffset? PausedAtUtc,
    [property: Id(5)] int PausedDurationMs,
    [property: Id(6)] int DriftAdjustmentMs,
    [property: Id(7)] int LastKnownAudioOffsetMs,
    [property: Id(8)] DateTimeOffset? EndedAtUtc,
    [property: Id(9)] SelectedTrack Track,
    [property: Id(10)] int GameRoundNumber = 0,
    [property: Id(11)] int SongNumber = 0);
