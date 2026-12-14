using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Events;

public sealed record RoundStartedEvent(
    Guid RoundId,
    int RoundNumber,
    int GameRoundNumber,
    int SongNumber,
    SelectedTrack Track,
    int RevealSeed);

public sealed record PlaybackStartedEvent(
    Guid RoundId);

public sealed record CharRevealedEvent(
    Guid RoundId,
    IReadOnlyList<CharRevealDto> Reveals);

public sealed record GuessRejectedEvent(
    Guid RoundId,
    string PlayerSessionId,
    string Reason,
    int CooldownRemainingMs);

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

public sealed record PlaybackPausedEvent(
    Guid RoundId,
    int ElapsedMs,
    int LastKnownAudioOffsetMs);

public sealed record PlaybackResumedEvent(
    Guid RoundId,
    long PausedDeltaMs);

public sealed record PlaybackDriftAdjustedEvent(
    Guid RoundId,
    int AudioCurrentTimeMs,
    long DeltaMs);

public sealed record RoundCompletedEvent(
    Guid RoundId,
    int GameRoundNumber,
    int SongNumber,
    RoomStatus NextStatus);

public sealed record ScoreboardRevealCompletedEvent;

public sealed record SummaryAutoAdvanceStartedEvent;

public sealed record SummaryAutoAdvanceResetEvent(
    bool ResetSummaryTimer);
