using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Initial room music-source, scoring, and per-round plan configuration hydrated on room bind.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record RoomMusicSourceMetadata(
    [property: Id(0)] string ProviderType,
    [property: Id(1)] string? ExternalPlaylistId,
    [property: Id(2)] IReadOnlyList<Guid>? PlaylistTrackIds,
    [property: Id(3)] int SongsPerRound = 1,
    [property: Id(4)] ScoringMode ScoringMode = ScoringMode.Absolute,
    [property: Id(5)] IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    [property: Id(6)] string? DisplayTokenHash = null,
    [property: Id(7)] bool EndSongEarlyEnabled = true,
    [property: Id(8)] bool AutoAdvanceEnabled = false,
    [property: Id(9)] int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    [property: Id(10)] int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);
