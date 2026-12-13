namespace Musically.API.Persistence.RoomState;

public sealed record RecoveredRoundRecord(
    Guid RoundId,
    int RoundNumber,
    int RevealSeed,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? PausedAtUtc,
    int PausedDurationMs,
    int DriftAdjustmentMs,
    int LastKnownAudioOffsetMs,
    DateTimeOffset? EndedAtUtc,
    SelectedTrack Track,
    int GameRoundNumber = 0,
    int SongNumber = 0);
