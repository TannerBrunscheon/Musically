using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Causal event recorded when a song round enters buffering with its resolved track and reveal seed.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundStartedEvent(
    Guid RoundId,
    int RoundNumber,
    int GameRoundNumber,
    int SongNumber,
    SelectedTrack Track,
    int RevealSeed);

/// <summary>
/// [Layer 0] Causal event recorded when host playback begins for the active song.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlaybackStartedEvent(
    Guid RoundId);

/// <summary>
/// [Layer 0] Causal event recorded when scheduled reveal characters unlock during play.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record CharRevealedEvent(
    Guid RoundId,
    IReadOnlyList<CharRevealDto> Reveals);

/// <summary>
/// [Layer 0] Causal event recorded when a player guess is rejected with a cooldown penalty.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record GuessRejectedEvent(
    Guid RoundId,
    string PlayerSessionId,
    string Reason,
    int CooldownRemainingMs,
    int PenaltyApplied = 0);

/// <summary>
/// [Layer 0] Causal event recorded when a player solves a song title or artist part.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PartSolvedEvent(
    Guid RoundId,
    int GameRoundNumber,
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    RevealTarget Target,
    int SolveTimeMs,
    int PointsAwarded,
    int RankInRound);

/// <summary>
/// [Layer 0] Causal event recorded when a player chooses to give up on the active song.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlayerPassedEvent(
    Guid RoundId,
    string PlayerSessionId,
    Guid PublicPlayerId,
    string DisplayName);

/// <summary>
/// [Layer 0] Causal event recorded when song playback pauses.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlaybackPausedEvent(
    Guid RoundId,
    int ElapsedMs,
    int LastKnownAudioOffsetMs);

/// <summary>
/// [Layer 0] Causal event recorded when song playback resumes after a pause.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlaybackResumedEvent(
    Guid RoundId,
    long PausedDeltaMs);

/// <summary>
/// [Layer 0] Causal event recorded when playback timeline drift is resynchronized.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record PlaybackDriftAdjustedEvent(
    Guid RoundId,
    int AudioCurrentTimeMs,
    long DeltaMs);

/// <summary>
/// [Layer 0] Causal event recorded when a song ends and transitions into a summary or finished state.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record RoundCompletedEvent(
    Guid RoundId,
    int GameRoundNumber,
    int SongNumber,
    RoomStatus NextStatus,
    bool CountAsPlayedSong = true);

/// <summary>
/// [Layer 0] Causal event recorded when the server tick advances bottom-up scoreboard reveal progress by one step.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record ScoreboardRevealStepAdvancedEvent(
    int RevealedStepIndex,
    int TotalRevealSteps);

/// <summary>
/// [Layer 0] Causal event recorded when the scoreboard reveal animation finishes.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record ScoreboardRevealCompletedEvent;

/// <summary>
/// [Layer 0] Causal event recorded when summary auto-advance starts dispatching the next step.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record SummaryAutoAdvanceStartedEvent;

/// <summary>
/// [Layer 0] Causal event recorded when summary auto-advance resets after failure or host disconnect.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
public sealed record SummaryAutoAdvanceResetEvent(
    bool ResetSummaryTimer);
